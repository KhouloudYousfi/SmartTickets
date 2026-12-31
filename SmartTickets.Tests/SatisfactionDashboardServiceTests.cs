using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SmartTickets.Api.Controllers;
using SmartTickets.Core.DTOs.Satisfaction;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Core.Interfaces;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.Services;
using SmartTickets.ML.DTOs;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Ranking.Services;

namespace SmartTickets.Tests;

public sealed class SatisfactionDashboardServiceTests
{
    [Fact]
    public async Task Pagination_ReusesPredictionRunWithoutReInference()
    {
        await using var db = CreateDatabase();
        await AddTicketsAsync(db,
            Ticket(1, "low", DateTime.UtcNow.AddDays(-3)),
            Ticket(2, "medium", DateTime.UtcNow.AddDays(-2)),
            Ticket(3, "high", DateTime.UtcNow.AddDays(-1)));

        var fake = new FakePredictionService(id => Prediction(id == 1 ? 2.1f : id == 2 ? 2.4f : 4.1f));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new SatisfactionDashboardService(
            db,
            fake,
            NullLogger<SatisfactionDashboardService>.Instance,
            dashboardRunCache: cache);

        var first = await service.GetAsync(new SatisfactionTicketQuery
        {
            Page = 1,
            PageSize = 1,
            Sort = "predictedSatisfaction",
            SortDirection = "asc"
        });
        Assert.Equal(3, fake.CallCount);
        Assert.NotNull(first.DashboardRunId);

        var second = await service.GetAsync(new SatisfactionTicketQuery
        {
            DashboardRunId = first.DashboardRunId,
            Page = 2,
            PageSize = 1,
            Sort = "predictedSatisfaction",
            SortDirection = "asc"
        });

        Assert.Equal(3, fake.CallCount);
        Assert.Equal(2, second.RiskTickets.Items.Single().TicketId);
        Assert.Equal(2, second.RiskTickets.TotalCount);
        Assert.Equal(2, second.RiskTickets.Page);
    }

    [Fact]
    public async Task FilterChange_ReusesPredictionRunWithoutReInference()
    {
        await using var db = CreateDatabase();
        await AddTicketsAsync(db,
            Ticket(1, "low", DateTime.UtcNow.AddDays(-3)),
            Ticket(2, "medium", DateTime.UtcNow.AddDays(-2)),
            Ticket(3, "high", DateTime.UtcNow.AddDays(-1)));

        var fake = new FakePredictionService(id => Prediction(id == 1 ? 2.1f : id == 2 ? 2.4f : 4.1f));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new SatisfactionDashboardService(
            db,
            fake,
            NullLogger<SatisfactionDashboardService>.Instance,
            dashboardRunCache: cache);

        var first = await service.GetAsync(new SatisfactionTicketQuery
        {
            Page = 1,
            PageSize = 20,
            Sort = "predictedSatisfaction",
            SortDirection = "asc"
        });
        Assert.Equal(3, fake.CallCount);

        var filtered = await service.GetAsync(new SatisfactionTicketQuery
        {
            DashboardRunId = first.DashboardRunId,
            Search = "medium",
            Page = 1,
            PageSize = 20,
            Sort = "predictedSatisfaction",
            SortDirection = "asc"
        });

        Assert.Equal(3, fake.CallCount);
        Assert.Equal(1, filtered.RiskTickets.TotalCount);
        Assert.Equal(2, filtered.RiskTickets.Items.Single().TicketId);
    }

    [Fact]
    public async Task ApiContainer_InjectsCachedSatisfactionDashboardAndMapsExpiredRuns()
    {
        var fake = new FakePredictionService(_ => Prediction(2.4f));
        var services = new ServiceCollection();
        var databaseName = Guid.NewGuid().ToString();
        services.AddLogging();
        services.AddMemoryCache();
        services.AddDbContext<AppDbContext>(options =>
            options.UseInMemoryDatabase(databaseName));
        services.AddSingleton<ISatisfactionPredictionService>(fake);
        services.AddSingleton(Mock.Of<ISlaPredictionService>());
        services.AddSingleton(Mock.Of<ITopsisRankingService>());
        services.AddSingleton(Mock.Of<IModelProvider>());
        services.AddSingleton(Mock.Of<IWebHostEnvironment>());
        services.AddScoped<ISlaPredictionDashboardService, SlaPredictionDashboardService>();
        services.AddScoped<ISatisfactionDashboardService, SatisfactionDashboardService>();
        services.AddTransient<PredictionsController>();

        using var provider = services.BuildServiceProvider(validateScopes: true);
        using (var seedScope = provider.CreateScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Companies.Add(new Companies { Id = 1, RaisonSociale = "Client test" });
            db.Tickets.AddRange(
                Ticket(1, "low", DateTime.UtcNow.AddDays(-2)),
                Ticket(2, "medium", DateTime.UtcNow.AddDays(-1)));
            await db.SaveChangesAsync();
        }

        using var scope = provider.CreateScope();
        var dashboard = scope.ServiceProvider.GetRequiredService<ISatisfactionDashboardService>();
        Assert.IsType<SatisfactionDashboardService>(dashboard);
        Assert.Equal(1, services.Count(descriptor =>
            descriptor.ServiceType == typeof(ISatisfactionDashboardService)));

        var controller = scope.ServiceProvider.GetRequiredService<PredictionsController>();
        var firstAction = await controller.GetSatisfactionDashboard(new SatisfactionTicketQuery
        {
            Page = 1,
            PageSize = 1,
            Sort = "predictedSatisfaction",
            SortDirection = "asc"
        });
        var firstResponse = Assert.IsType<OkObjectResult>(firstAction.Result).Value
            as SatisfactionDashboardResponse;
        var runId = Assert.IsType<string>(firstResponse?.DashboardRunId);
        Assert.Equal(2, fake.CallCount);

        var secondAction = await controller.GetSatisfactionDashboard(new SatisfactionTicketQuery
        {
            DashboardRunId = runId,
            Page = 2,
            PageSize = 1,
            Sort = "predictedSatisfaction",
            SortDirection = "asc"
        });
        var secondResponse = Assert.IsType<OkObjectResult>(secondAction.Result).Value
            as SatisfactionDashboardResponse;

        Assert.Equal(2, fake.CallCount);
        Assert.Equal(2, secondResponse?.RiskTickets.Items.Single().TicketId);
        Assert.Equal(runId, secondResponse?.DashboardRunId);

        var expiredAction = await controller.GetSatisfactionDashboard(new SatisfactionTicketQuery
        {
            DashboardRunId = "expired-run"
        });
        Assert.Equal(
            StatusCodes.Status410Gone,
            Assert.IsType<ObjectResult>(expiredAction.Result).StatusCode);
    }

    [Fact]
    public async Task RiskTable_ContainsOnlyPredictionsBelowThreshold_AndPaginates()
    {
        await using var db = CreateDatabase();
        await AddTicketsAsync(db,
            Ticket(1, "low", DateTime.UtcNow.AddDays(-3)),
            Ticket(2, "high", DateTime.UtcNow.AddDays(-2)),
            Ticket(3, "low-two", DateTime.UtcNow.AddDays(-1)));

        var fake = new FakePredictionService(id => id switch
        {
            1 => Prediction(2.1f),
            2 => Prediction(4.1f),
            _ => Prediction(2.4f)
        });
        var service = CreateService(db, fake);

        var result = await service.GetAsync(new SatisfactionTicketQuery { Page = 1, PageSize = 1 });

        Assert.Equal(3, fake.CallCount);
        Assert.Equal(2, result.Kpis.LowSatisfactionTickets);
        Assert.Equal(2, result.Kpis.AtRiskTickets);
        Assert.Equal(2, result.RiskTickets.TotalCount);
        Assert.Equal(2, result.RiskTickets.TotalPages);
        Assert.Single(result.RiskTickets.Items);
        Assert.All(result.RiskTickets.Items, item => Assert.True(item.PredictedSatisfaction < SatisfactionBusinessRules.LowSatisfactionThreshold));
    }
    [Fact]
    public async Task RiskTable_SortsByDateAndRejectsUnknownSort()
    {
        await using var db = CreateDatabase();
        await AddTicketsAsync(db, Ticket(1, "old", DateTime.UtcNow.AddDays(-2)), Ticket(2, "new", DateTime.UtcNow.AddDays(-1)));
        var service = CreateService(db, id => Prediction(id == 1 ? 2.5f : 2.4f));

        var descending = await service.GetAsync(new SatisfactionTicketQuery
        {
            Sort = "date",
            SortDirection = "desc"
        });

        Assert.Equal(2, descending.RiskTickets.Items[0].TicketId);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.GetAsync(new SatisfactionTicketQuery { Sort = "unknown" }));
    }

    [Fact]
    public async Task Dashboard_UsesRecordedClosedNotesAndKeepsPredictionsSeparate()
    {
        await using var db = CreateDatabase();
        var now = DateTime.UtcNow;
        var currentMonthStart = ReportPeriodHelper.ResolveTunisMonthStartUtc(now);
        await AddTicketsAsync(db,
            Ticket(1, "current with stored note", now.AddDays(-1), TicketStatus.Ouvert, 1),
            Ticket(2, "historical two", currentMonthStart.AddMonths(-1).AddDays(5), TicketStatus.Clos, 2),
            Ticket(3, "historical four", currentMonthStart.AddMonths(-1).AddDays(6), TicketStatus.Clos, 4),
            Ticket(4, "current-month historical", now.AddHours(-2), TicketStatus.Clos, 5),
            Ticket(5, "closed without note", currentMonthStart.AddMonths(-1).AddDays(7), TicketStatus.Clos));

        var service = CreateService(db, _ => Prediction(4.5f, actual: 1));
        var result = await service.GetAsync();

        Assert.Equal(3, result.RecordedNoteCount);
        Assert.Equal(11d / 3d, result.AverageRecordedSatisfaction!.Value, 5);
        Assert.Equal(4d, result.MedianRecordedSatisfaction);
        Assert.Equal(new[] { 2, 4, 5 }, result.RecordedScoreDistribution.Select(item => item.Note));
        Assert.Equal(new[] { 1, 1, 1 }, result.RecordedScoreDistribution.Select(item => item.Count));
        Assert.Equal(1d, result.RecordedScoreDistribution.Sum(item => item.Percentage));
        Assert.Equal(4.5d, result.Kpis.AveragePredictedSatisfaction);
        Assert.Equal(1.5d, result.Kpis.MeanSatisfactionGap);
        Assert.Equal("Improving", result.Kpis.Trend);
        Assert.Contains(result.ActualVsPredicted, point => point.Actual == 3d && point.ActualCount == 2);
        Assert.Equal(5d, result.CurrentMonthRecordedObservation!.Average);
        Assert.Equal(1, result.CurrentMonthRecordedObservation.Count);
        Assert.DoesNotContain(result.ActualVsPredicted, point => point.Actual == 5d);
    }

    [Fact]
    public async Task Dashboard_GroupsRecordedNotesByTunisMonthAcrossYearBoundary()
    {
        await using var db = CreateDatabase();
        var asOf = new DateTimeOffset(2027, 1, 1, 0, 30, 0, TimeSpan.Zero);
        var decemberClosure = new DateTime(2026, 12, 31, 22, 59, 59, DateTimeKind.Utc);
        var januaryBoundaryClosure = new DateTime(2026, 12, 31, 23, 0, 0, DateTimeKind.Utc);
        var priorJanuaryClosure = new DateTime(2025, 12, 31, 23, 0, 0, DateTimeKind.Utc);
        var utcMonthBoundaryBefore = new DateTime(2026, 11, 30, 23, 59, 59, DateTimeKind.Utc);
        var utcMonthBoundaryAfter = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var decemberTicket = Ticket(
            1, "December close", decemberClosure.AddMinutes(-1), TicketStatus.Clos, 2);
        decemberTicket.DateFermeture = decemberClosure;
        var januaryBoundaryTicket = Ticket(
            2, "January boundary close", januaryBoundaryClosure.AddMinutes(-1), TicketStatus.Clos, 4);
        januaryBoundaryTicket.DateFermeture = januaryBoundaryClosure;
        var priorJanuaryTicket = Ticket(
            3, "Prior January close", priorJanuaryClosure.AddMinutes(-1), TicketStatus.Clos, 3);
        priorJanuaryTicket.DateFermeture = priorJanuaryClosure;
        var utcBoundaryBeforeTicket = Ticket(
            4, "Before UTC month boundary", utcMonthBoundaryBefore.AddMinutes(-1), TicketStatus.Clos, 1);
        utcBoundaryBeforeTicket.DateFermeture = utcMonthBoundaryBefore;
        var utcBoundaryAfterTicket = Ticket(
            5, "After UTC month boundary", utcMonthBoundaryAfter.AddMinutes(-1), TicketStatus.Clos, 5);
        utcBoundaryAfterTicket.DateFermeture = utcMonthBoundaryAfter;
        await AddTicketsAsync(
            db,
            decemberTicket,
            januaryBoundaryTicket,
            priorJanuaryTicket,
            utcBoundaryBeforeTicket,
            utcBoundaryAfterTicket);

        var service = new SatisfactionDashboardService(
            db,
            new FakePredictionService(_ => Prediction(4f)),
            NullLogger<SatisfactionDashboardService>.Instance,
            timeProvider: new SmartTickets.Tests.Report.ManualTimeProvider(asOf));
        var result = await service.GetAsync();

        Assert.Contains(result.ActualVsPredicted, point =>
            point.Period == "2026-12" && point.Actual == 8d / 3d && point.ActualCount == 3);
        Assert.Contains(result.ActualVsPredicted, point =>
            point.Period == "2026-01" && point.Actual == 3d && point.ActualCount == 1);
        Assert.DoesNotContain(result.ActualVsPredicted, point => point.Period == "2027-01");
        Assert.Equal("2027-01", result.CurrentMonthRecordedObservation?.Month);
        Assert.Equal(4d, result.CurrentMonthRecordedObservation?.Average);
        Assert.Equal(1, result.CurrentMonthRecordedObservation?.Count);
    }

    [Fact]
    public async Task ClientTrends_CompareCompletePeriodsAndExcludeClientsBelowTheMinimumNoteCount()
    {
        await using var db = CreateDatabase();
        var now = DateTime.UtcNow;
        var currentMonthStart = ReportPeriodHelper.ResolveTunisMonthStartUtc(now);
        var recentPeriodStart = ReportPeriodHelper.AddTunisMonthsUtc(
            currentMonthStart,
            -SatisfactionBusinessRules.ClientTrendPeriodMonths);
        var previousPeriodStart = ReportPeriodHelper.AddTunisMonthsUtc(
            currentMonthStart,
            -SatisfactionBusinessRules.ClientTrendPeriodMonths * 2);
        var tickets = new List<Ticket>();
        var ticketId = 1;

        for (var index = 0; index < SatisfactionBusinessRules.MinimumClientTrendNotesPerPeriod; index++)
        {
            tickets.Add(Ticket(
                ticketId++,
                $"client one previous {index}",
                previousPeriodStart.AddDays(10 + index),
                TicketStatus.Clos,
                4,
                clientId: 1));
            tickets.Add(Ticket(
                ticketId++,
                $"client one recent {index}",
                recentPeriodStart.AddDays(10 + index),
                TicketStatus.Clos,
                2,
                clientId: 1));
            tickets.Add(Ticket(
                ticketId++,
                $"client two previous {index}",
                previousPeriodStart.AddDays(20 + index),
                TicketStatus.Clos,
                4,
                clientId: 2));
        }

        for (var index = 0; index < SatisfactionBusinessRules.MinimumClientTrendNotesPerPeriod - 1; index++)
        {
            tickets.Add(Ticket(
                ticketId++,
                $"client two recent {index}",
                recentPeriodStart.AddDays(20 + index),
                TicketStatus.Clos,
                2,
                clientId: 2));
        }

        tickets.Add(Ticket(
            ticketId,
            "client two invalid recent note",
            recentPeriodStart.AddDays(30),
            TicketStatus.Clos,
            6,
            clientId: 2));
        await AddTicketsAsync(db, tickets.ToArray());

        var result = await CreateService(db, _ => Prediction(4f)).GetAsync();

        Assert.Equal(ReportPeriodHelper.ResolveTunisMonth(previousPeriodStart).ToString("yyyy-MM"),
            result.ClientTrends.PreviousPeriodStart);
        Assert.Equal(ReportPeriodHelper.ResolveTunisMonth(recentPeriodStart).ToString("yyyy-MM"),
            result.ClientTrends.RecentPeriodStart);
        Assert.Equal(SatisfactionBusinessRules.ClientTrendPeriodMonths, result.ClientTrends.PeriodMonths);
        Assert.Equal(SatisfactionBusinessRules.MinimumClientTrendNotesPerPeriod, result.ClientTrends.MinimumNotesPerPeriod);
        var client = Assert.Single(result.ClientTrends.Clients);
        Assert.Equal(1, client.ClientId);
        Assert.Equal("Client test", client.ClientName);
        Assert.Equal(4d, client.PreviousAverage);
        Assert.Equal(5, client.PreviousNoteCount);
        Assert.Equal(2d, client.RecentAverage);
        Assert.Equal(5, client.RecentNoteCount);
        Assert.Equal(-2d, client.ChangeInAverage);
    }

    [Fact]
    public async Task Dashboard_ExcludesInvalidAndFutureNotesFromRealMetricsAndUsesOnlyValidMonthlyObservations()
    {
        await using var db = CreateDatabase();
        var now = DateTime.UtcNow;
        var currentMonthStart = ReportPeriodHelper.ResolveTunisMonthStartUtc(now);
        await AddTicketsAsync(db,
            Ticket(1, "three months ago", ReportPeriodHelper.AddTunisMonthsUtc(currentMonthStart, -3).AddDays(5), TicketStatus.Clos, 2),
            Ticket(2, "two months ago", ReportPeriodHelper.AddTunisMonthsUtc(currentMonthStart, -2).AddDays(5), TicketStatus.Clos, 4),
            Ticket(3, "previous month one", ReportPeriodHelper.AddTunisMonthsUtc(currentMonthStart, -1).AddDays(5), TicketStatus.Clos, 1),
            Ticket(4, "previous month five", ReportPeriodHelper.AddTunisMonthsUtc(currentMonthStart, -1).AddDays(6), TicketStatus.Clos, 5),
            Ticket(5, "invalid zero", ReportPeriodHelper.AddTunisMonthsUtc(currentMonthStart, -1).AddDays(7), TicketStatus.Clos, 0),
            Ticket(6, "invalid negative", ReportPeriodHelper.AddTunisMonthsUtc(currentMonthStart, -1).AddDays(8), TicketStatus.Clos, -1),
            Ticket(7, "invalid above five", ReportPeriodHelper.AddTunisMonthsUtc(currentMonthStart, -1).AddDays(9), TicketStatus.Clos, 6),
            Ticket(8, "closed without note", ReportPeriodHelper.AddTunisMonthsUtc(currentMonthStart, -1).AddDays(10), TicketStatus.Clos),
            Ticket(9, "open with a note", now.AddHours(-2), TicketStatus.Ouvert, 3),
            Ticket(10, "future creation", now.AddHours(1), TicketStatus.Clos, 5),
            Ticket(11, "future closure", now.AddMinutes(-30), TicketStatus.Clos, 4),
            Ticket(12, "current month valid", now.AddHours(-2), TicketStatus.Clos, 5),
            Ticket(13, "current month invalid", now.AddHours(-3), TicketStatus.Clos, 6));

        var result = await CreateService(db, _ => Prediction(4.5f)).GetAsync();

        Assert.Equal(5, result.RecordedNoteCount);
        Assert.Equal(3.4d, result.AverageRecordedSatisfaction!.Value, 5);
        Assert.Equal(4d, result.MedianRecordedSatisfaction);
        Assert.Equal(new[] { (1, 1), (2, 1), (4, 1), (5, 2) },
            result.RecordedScoreDistribution.Select(item => (item.Note, item.Count)));
        var previousMonth = result.ActualVsPredicted.Single(point =>
            point.Period == ReportPeriodHelper.ResolveTunisMonth(
                ReportPeriodHelper.AddTunisMonthsUtc(currentMonthStart, -1)).ToString("yyyy-MM"));
        Assert.Equal(3d, previousMonth.Actual);
        Assert.Equal(2, previousMonth.ActualCount);
        Assert.True(result.CurrentMonthRecordedObservation!.IsAvailable);
        Assert.Equal(5d, result.CurrentMonthRecordedObservation.Average);
        Assert.Equal(1, result.CurrentMonthRecordedObservation.Count);
        var currentPoint = result.ActualVsPredicted.Single(point =>
            point.Period == ReportPeriodHelper.ResolveTunisMonth(currentMonthStart).ToString("yyyy-MM"));
        Assert.Null(currentPoint.Actual);
        Assert.Equal(4.5d, currentPoint.Predicted);
        Assert.Equal(1, currentPoint.PredictedCount);
        Assert.Equal(4.5d, result.Kpis.AveragePredictedSatisfaction);
    }

    [Fact]
    public async Task Dashboard_LeavesRealStatisticsUnavailableWhenNoValidNotesOrPredictionsExist()
    {
        await using var db = CreateDatabase();
        var now = DateTime.UtcNow;
        await AddTicketsAsync(db,
            Ticket(1, "zero", now.AddDays(-3), TicketStatus.Clos, 0),
            Ticket(2, "negative", now.AddDays(-2), TicketStatus.Clos, -1),
            Ticket(3, "above range", now.AddDays(-1), TicketStatus.Clos, 6),
            Ticket(4, "open note", now.AddHours(-1), TicketStatus.Ouvert, 5));

        var result = await CreateService(db, _ => Prediction(float.NaN)).GetAsync();

        Assert.Equal(0, result.RecordedNoteCount);
        Assert.Null(result.AverageRecordedSatisfaction);
        Assert.Null(result.MedianRecordedSatisfaction);
        Assert.Empty(result.RecordedScoreDistribution);
        Assert.Null(result.Kpis.AveragePredictedSatisfaction);
        Assert.Equal(0, result.SuccessfulPredictions);
        Assert.Equal(1, result.FailedPredictions);
    }

    [Fact]
    public async Task Dashboard_DoesNotUsePredictionAsFallbackWhenNoRealNotesExist()
    {
        await using var db = CreateDatabase();
        var now = DateTime.UtcNow;
        await AddTicketsAsync(db,
            Ticket(1, "invalid closed note", now.AddDays(-2), TicketStatus.Clos, 0),
            Ticket(2, "open ticket with prediction", now.AddDays(-1), TicketStatus.Ouvert));

        var result = await CreateService(db, _ => Prediction(4.5f)).GetAsync();

        Assert.Equal(0, result.RecordedNoteCount);
        Assert.Null(result.AverageRecordedSatisfaction);
        Assert.Null(result.MedianRecordedSatisfaction);
        Assert.Empty(result.RecordedScoreDistribution);
        Assert.Equal(4.5d, result.Kpis.AveragePredictedSatisfaction);
    }

    [Fact]
    public async Task Dashboard_RealSatisfactionStatisticsAreIndependentOfSlaInputs()
    {
        await using var db = CreateDatabase();
        var client = await db.Companies.SingleAsync(company => company.Id == 1);
        client.MaxHeuresTraitementTicket = 8;
        var ticket = Ticket(
            1,
            "recorded note",
            DateTime.UtcNow.AddDays(-2),
            TicketStatus.Clos,
            4,
            priority: TicketPriority.Medium);
        await AddTicketsAsync(db, ticket);
        var service = CreateService(db, _ => Prediction(4f));

        var beforeSlaInputChange = await service.GetAsync();
        ticket.Priorite = TicketPriority.High;
        client.MaxHeuresTraitementTicket = 1;
        await db.SaveChangesAsync();
        var afterSlaInputChange = await service.GetAsync();

        Assert.Equal(beforeSlaInputChange.RecordedNoteCount, afterSlaInputChange.RecordedNoteCount);
        Assert.Equal(beforeSlaInputChange.AverageRecordedSatisfaction, afterSlaInputChange.AverageRecordedSatisfaction);
        Assert.Equal(beforeSlaInputChange.MedianRecordedSatisfaction, afterSlaInputChange.MedianRecordedSatisfaction);
        Assert.Equal(
            beforeSlaInputChange.RecordedScoreDistribution.Select(item => (item.Note, item.Count)),
            afterSlaInputChange.RecordedScoreDistribution.Select(item => (item.Note, item.Count)));
    }

    [Fact]
    public async Task Dashboard_ExcludesFailedAndInvalidPredictions()
    {
        await using var db = CreateDatabase();
        await AddTicketsAsync(db,
            Ticket(1, "valid", DateTime.UtcNow.AddDays(-3)),
            Ticket(2, "invalid", DateTime.UtcNow.AddDays(-2)),
            Ticket(3, "failed", DateTime.UtcNow.AddDays(-1)));
        var service = CreateService(db, id => id switch
        {
            1 => Prediction(3.5f),
            2 => Prediction(float.NaN),
            _ => throw new InvalidOperationException("prediction failure")
        });

        var result = await service.GetAsync();

        Assert.Equal(1, result.Kpis.TicketsAnalyzed);
        Assert.Equal(3.5, result.Kpis.AveragePredictedSatisfaction);
        Assert.Equal("InsufficientData", result.Kpis.Trend);
        Assert.Equal(3, result.TotalEligible);
        Assert.Equal(1, result.SuccessfulPredictions);
        Assert.Equal(2, result.FailedPredictions);
        Assert.True(result.IsPartialResult);
    }

    [Fact]
    public async Task Dashboard_DoesNotPredictFutureOpenTickets()
    {
        await using var db = CreateDatabase();
        await AddTicketsAsync(db,
            Ticket(1, "current", DateTime.UtcNow.AddHours(-1), TicketStatus.Ouvert),
            Ticket(2, "future", DateTime.UtcNow.AddHours(1), TicketStatus.Ouvert));
        var fake = new FakePredictionService(_ => Prediction(4f));

        var result = await CreateService(db, fake).GetAsync();

        Assert.Equal(1, fake.CallCount);
        Assert.Equal(1, result.TotalEligible);
        Assert.Equal(1, result.SuccessfulPredictions);
    }

    [Fact]
    public async Task RiskTable_AppliesSearchAndRejectsInvalidPageSize()
    {
        await using var db = CreateDatabase();
        await AddTicketsAsync(db,
            Ticket(1, "network outage", DateTime.UtcNow.AddDays(-2)),
            Ticket(2, "hardware issue", DateTime.UtcNow.AddDays(-1)));
        var service = CreateService(db, id => Prediction(id == 1 ? 2.4f : 2.3f));

        var filtered = await service.GetAsync(new SatisfactionTicketQuery { Search = "network" });

        Assert.Equal(1, filtered.RiskTickets.TotalCount);
        Assert.Equal(1, filtered.RiskTickets.Items[0].TicketId);
        var searchedByVisibleId = await service.GetAsync(new SatisfactionTicketQuery { Search = " #2 " });
        Assert.Equal(1, searchedByVisibleId.RiskTickets.TotalCount);
        Assert.Equal(2, searchedByVisibleId.RiskTickets.Items[0].TicketId);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            service.GetAsync(new SatisfactionTicketQuery { PageSize = SatisfactionBusinessRules.MaxPageSize + 1 }));
    }

    [Fact]
    public async Task Dashboard_ReturnsCompletePriorityMatrixAndScoreBuckets()
    {
        await using var db = CreateDatabase();
        await AddTicketsAsync(db, Ticket(1, "one", DateTime.UtcNow.AddDays(-1)));
        var service = CreateService(db, _ => Prediction(5f));

        var result = await service.GetAsync();

        Assert.Equal(20, result.SatisfactionByPriority.Count);
        Assert.Equal(9, result.ScoreDistribution.Count);
        Assert.Equal(1, result.ScoreDistribution[^1].Count);
        Assert.Equal(1, result.PredictionPopulationCount);
        Assert.Equal(0, result.RiskTicketCount);
        Assert.Empty(result.RiskTickets.Items);
        Assert.Equal(1, result.Distribution.Sum(item => item.Count));
        Assert.Equal(1, result.ScoreDistribution.Sum(item => item.Count));
    }


    [Fact]
    public async Task Dashboard_430PredictionsKeepFullDistributionAndRawScoreDiagnosticsSeparateFromRiskSubset()
    {
        await using var db = CreateDatabase();
        var tickets = Enumerable.Range(1, 430)
            .Select(id => Ticket(id, $"ticket-{id}", DateTime.UtcNow.AddMinutes(-id)))
            .ToArray();
        await AddTicketsAsync(db, tickets);

        var result = await CreateService(db, id => id switch
        {
            1 => Prediction(2.49f, raw: 2.49f),
            <= 157 => Prediction(3.5f, raw: 3.5f),
            <= 317 => Prediction(4.2f, raw: 4.2f),
            _ => Prediction(4.7f, raw: 4.7f)
        }).GetAsync(new SatisfactionTicketQuery { PageSize = 100 });

        Assert.Equal(430, result.PredictionPopulationCount);
        Assert.Equal(430, result.Kpis.TicketsAnalyzed);
        Assert.Equal(430, result.Distribution.Sum(item => item.Count));
        Assert.Equal(430, result.ScoreDistribution.Sum(item => item.Count));
        Assert.Equal(new[] { 0, 273, 156, 1, 0 }, result.PredictionDistribution.Select(item => item.Count));
        Assert.Equal(1, result.RiskTicketCount);
        Assert.Equal(1, result.RiskTickets.TotalCount);
        Assert.Single(result.RiskTickets.Items);

        var diagnostics = result.ScoreDiagnostics;
        Assert.Equal(430, diagnostics.PredictionCount);
        Assert.Equal(430, diagnostics.RawScoreCount);
        Assert.Equal(2.49, diagnostics.MinimumRawScore!.Value, precision: 5);
        Assert.Equal(4.7, diagnostics.MaximumRawScore!.Value, precision: 5);
        var expectedMean = (
            (double)2.49f +
            156 * (double)3.5f +
            160 * (double)4.2f +
            113 * (double)4.7f) / 430;
        Assert.Equal(expectedMean, diagnostics.MeanRawScore!.Value, precision: 5);
        Assert.Equal(2.49, diagnostics.MinimumDisplayedScore!.Value, precision: 5);
        Assert.Equal(4.7, diagnostics.MaximumDisplayedScore!.Value, precision: 5);
        Assert.Equal(diagnostics.MeanRawScore, diagnostics.MeanDisplayedScore);
        Assert.Equal(0, diagnostics.CountBelow2);
        Assert.Equal(1, diagnostics.Count2ToLessThan3);
        Assert.Equal(156, diagnostics.Count3ToLessThan4);
        Assert.Equal(273, diagnostics.Count4ToLessThan5);
        Assert.Equal(0, diagnostics.CountAt5);
        Assert.Equal(diagnostics.CountBelow2 + diagnostics.Count2ToLessThan3, result.RiskTicketCount);
    }

    [Fact]
    public async Task Dashboard_RiskFiltersDoNotChangePredictionPopulationOrDistributions()
    {
        await using var db = CreateDatabase();
        await AddTicketsAsync(db, Ticket(1, "one", DateTime.UtcNow.AddDays(-2)), Ticket(2, "two", DateTime.UtcNow.AddDays(-1)));
        var service = CreateService(db, id => Prediction(id == 1 ? 2.49f : 4f));

        var unfiltered = await service.GetAsync();
        var filtered = await service.GetAsync(new SatisfactionTicketQuery { Search = "no matching risk ticket" });

        Assert.Equal(unfiltered.PredictionPopulationCount, filtered.PredictionPopulationCount);
        Assert.Equal(unfiltered.Distribution.Select(item => item.Count), filtered.Distribution.Select(item => item.Count));
        Assert.Equal(unfiltered.ScoreDistribution.Select(item => item.Count), filtered.ScoreDistribution.Select(item => item.Count));
        Assert.Equal(1, unfiltered.RiskTicketCount);
        Assert.Equal(1, filtered.RiskTicketCount);
        Assert.Empty(filtered.RiskTickets.Items);
        Assert.Equal(0, filtered.RiskTickets.TotalCount);
    }

    [Fact]
    public async Task RiskTable_UsesStrictThresholdBoundary()
    {
        await using var db = CreateDatabase();
        await AddTicketsAsync(db,
            Ticket(1, "1.99", DateTime.UtcNow.AddMinutes(-8)),
            Ticket(2, "2.0", DateTime.UtcNow.AddMinutes(-7)),
            Ticket(3, "2.99", DateTime.UtcNow.AddMinutes(-6)),
            Ticket(4, "3.0", DateTime.UtcNow.AddMinutes(-5)),
            Ticket(5, "3.99", DateTime.UtcNow.AddMinutes(-4)),
            Ticket(6, "4.0", DateTime.UtcNow.AddMinutes(-3)),
            Ticket(7, "4.99", DateTime.UtcNow.AddMinutes(-2)),
            Ticket(8, "5.0", DateTime.UtcNow.AddMinutes(-1)));

        var result = await CreateService(db, id => id switch
        {
            1 => Prediction(1.99f),
            2 => Prediction(2.0f),
            3 => Prediction(2.99f),
            4 => Prediction(3.0f),
            5 => Prediction(3.99f),
            6 => Prediction(4.0f),
            7 => Prediction(4.99f),
            _ => Prediction(5.0f)
        }).GetAsync(new SatisfactionTicketQuery { PageSize = 100 });

        Assert.Equal(3, result.Kpis.AtRiskTickets);
        Assert.Equal(3, result.RiskTickets.TotalCount);
        Assert.Equal(1, result.RiskTickets.TotalPages);
        Assert.Equal(new[] { 1, 2, 3 }, result.RiskTickets.Items.Select(item => item.TicketId));
        Assert.Equal(
            new[] { "Très satisfait", "Satisfait", "Neutre", "Insatisfait", "Très insatisfait" },
            result.Distribution.Select(item => item.Level));
    }

    [Fact]
    public async Task RiskTable_AppliesLevelCategoryAgentPriorityAndClientSearch()
    {
        await using var db = CreateDatabase();
        db.Agents.Add(new Agent
        {
            Id = 1, Prenom = "Ada", Nom = "Lovelace", Email = "testuser002@fixture-domain03.example.invalid",
            Telephone = "1", Role = "Agent", Poste = "Support", Departement = "IT"
        });
        await db.SaveChangesAsync();
        await AddTicketsAsync(db,
            Ticket(1, "title match", DateTime.UtcNow.AddDays(-5), category: 2, priority: TicketPriority.High, clientId: 2, agentId: 1),
            Ticket(2, "other", DateTime.UtcNow.AddDays(-4), category: 3, priority: TicketPriority.Low));
        var service = CreateService(db, id => Prediction(id == 1 ? 2.4f : 3.5f));

        Assert.Equal(1, (await service.GetAsync(new SatisfactionTicketQuery { SatisfactionLevel = "Insatisfait" })).RiskTickets.TotalCount);
        Assert.Equal(1, (await service.GetAsync(new SatisfactionTicketQuery { Category = "Developpement" })).RiskTickets.TotalCount);
        Assert.Equal(1, (await service.GetAsync(new SatisfactionTicketQuery { Agent = "Ada Lovelace" })).RiskTickets.TotalCount);
        Assert.Equal(1, (await service.GetAsync(new SatisfactionTicketQuery { Priority = "High" })).RiskTickets.TotalCount);
        Assert.Equal(1, (await service.GetAsync(new SatisfactionTicketQuery { Search = "Client cible" })).RiskTickets.TotalCount);
    }

    [Fact]
    public async Task RiskTable_SortsBothFieldsAndUsesTicketIdTieBreaker()
    {
        await using var db = CreateDatabase();
        await AddTicketsAsync(db,
            Ticket(2, "second", DateTime.UtcNow.AddDays(-2)),
            Ticket(1, "first", DateTime.UtcNow.AddDays(-1)),
            Ticket(3, "third", DateTime.UtcNow.AddDays(-3)));
        var service = CreateService(db, id => Prediction(id == 1 ? 2.0f : id == 2 ? 2.0f : 2.4f));

        var satisfactionAsc = await service.GetAsync(new SatisfactionTicketQuery { Sort = "predictedSatisfaction", SortDirection = "asc", PageSize = 100 });
        var satisfactionDesc = await service.GetAsync(new SatisfactionTicketQuery { Sort = "predictedSatisfaction", SortDirection = "desc", PageSize = 100 });
        var dateAsc = await service.GetAsync(new SatisfactionTicketQuery { Sort = "date", SortDirection = "asc", PageSize = 100 });
        var dateDesc = await service.GetAsync(new SatisfactionTicketQuery { Sort = "date", SortDirection = "desc", PageSize = 100 });

        Assert.Equal(new[] { 1, 2, 3 }, satisfactionAsc.RiskTickets.Items.Select(item => item.TicketId));
        Assert.Equal(new[] { 3, 1, 2 }, satisfactionDesc.RiskTickets.Items.Select(item => item.TicketId));
        Assert.Equal(new[] { 3, 2, 1 }, dateAsc.RiskTickets.Items.Select(item => item.TicketId));
        Assert.Equal(new[] { 1, 2, 3 }, dateDesc.RiskTickets.Items.Select(item => item.TicketId));
        await Assert.ThrowsAsync<ArgumentException>(() => service.GetAsync(new SatisfactionTicketQuery { SortDirection = "sideways" }));
    }

    [Fact]
    public async Task Pagination_ValidatesBoundsAndReturnsEmptyOutOfRangePage()
    {
        await using var db = CreateDatabase();
        await AddTicketsAsync(db, Ticket(1, "one", DateTime.UtcNow.AddMinutes(-1)), Ticket(2, "two", DateTime.UtcNow));
        var service = CreateService(db, _ => Prediction(2.4f));

        var first = await service.GetAsync(new SatisfactionTicketQuery { Page = 1, PageSize = 1 });
        var second = await service.GetAsync(new SatisfactionTicketQuery { Page = 2, PageSize = 1 });
        var last = await service.GetAsync(new SatisfactionTicketQuery { Page = 2, PageSize = 100 });
        var outOfRange = await service.GetAsync(new SatisfactionTicketQuery { Page = 3, PageSize = 1 });

        Assert.Single(first.RiskTickets.Items);
        Assert.Single(second.RiskTickets.Items);
        Assert.Equal(1, last.RiskTickets.TotalPages);
        Assert.Empty(outOfRange.RiskTickets.Items);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.GetAsync(new SatisfactionTicketQuery { Page = 0 }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.GetAsync(new SatisfactionTicketQuery { Page = -1 }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.GetAsync(new SatisfactionTicketQuery { PageSize = 0 }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.GetAsync(new SatisfactionTicketQuery { PageSize = 101 }));
    }

    [Fact]
    public async Task Pagination_PreservesFiltersAndSortAndReturnsEmptyForOutOfRangePages()
    {
        await using var db = CreateDatabase();
        await AddTicketsAsync(db,
            Ticket(1, "eligible one", DateTime.UtcNow.AddDays(-1), category: 2),
            Ticket(2, "eligible two", DateTime.UtcNow.AddDays(-2), category: 2),
            Ticket(3, "eligible three", DateTime.UtcNow.AddDays(-3), category: 2),
            Ticket(4, "eligible four", DateTime.UtcNow.AddDays(-4), category: 2),
            Ticket(5, "eligible five", DateTime.UtcNow.AddDays(-5), category: 2),
            Ticket(6, "excluded by search", DateTime.UtcNow.AddDays(-6), category: 2),
            Ticket(7, "eligible but not at risk", DateTime.UtcNow.AddDays(-7), category: 2),
            Ticket(8, "eligible other category", DateTime.UtcNow.AddDays(-8), category: 3));
        var service = CreateService(db, id => id switch
        {
            1 => Prediction(2.3f),
            2 => Prediction(2.1f),
            3 => Prediction(2.4f),
            4 => Prediction(2.2f),
            5 => Prediction(2.4f),
            6 => Prediction(2.0f),
            7 => Prediction(4.0f),
            _ => Prediction(2.0f)
        });

        async Task<SatisfactionRiskTicketPage> GetPage(int page) =>
            (await service.GetAsync(new SatisfactionTicketQuery
            {
                Page = page,
                PageSize = 2,
                Search = "eligible",
                Category = "Developpement",
                Sort = "predictedSatisfaction",
                SortDirection = "asc"
            })).RiskTickets;

        var first = await GetPage(1);
        var middle = await GetPage(2);
        var last = await GetPage(3);
        var afterLast = await GetPage(4);
        var maximumPage = await GetPage(int.MaxValue);

        Assert.Equal(new[] { 2, 4 }, first.Items.Select(item => item.TicketId));
        Assert.Equal(new[] { 1, 3 }, middle.Items.Select(item => item.TicketId));
        Assert.Equal(new[] { 5 }, last.Items.Select(item => item.TicketId));
        Assert.Equal(5, last.TotalCount);
        Assert.Equal(3, last.TotalPages);
        Assert.Empty(afterLast.Items);
        Assert.Empty(maximumPage.Items);
        Assert.Equal(5, maximumPage.TotalCount);
        Assert.Equal(3, maximumPage.TotalPages);
    }

    [Fact]
    public async Task Pagination_AllowsMaximumPageSizeAndReturnsLastPartialPage()
    {
        await using var db = CreateDatabase();
        await AddTicketsAsync(db, Enumerable.Range(1, SatisfactionBusinessRules.MaxPageSize + 1)
            .Select(id => Ticket(id, $"ticket-{id}", DateTime.UtcNow.AddMinutes(-id)))
            .ToArray());
        var service = CreateService(db, _ => Prediction(2.4f));

        var result = await service.GetAsync(new SatisfactionTicketQuery
        {
            Page = 2,
            PageSize = SatisfactionBusinessRules.MaxPageSize
        });

        Assert.Equal(SatisfactionBusinessRules.MaxPageSize, result.RiskTickets.PageSize);
        Assert.Equal(2, result.RiskTickets.TotalPages);
        Assert.Equal(SatisfactionBusinessRules.MaxPageSize + 1, result.RiskTickets.TotalCount);
        Assert.Equal(SatisfactionBusinessRules.MaxPageSize + 1, result.RiskTickets.Items.Single().TicketId);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    [InlineData(0.9f)]
    [InlineData(5.1f)]
    public async Task InvalidPredictions_DoNotPolluteAggregates(float value)
    {
        await using var db = CreateDatabase();
        await AddTicketsAsync(db, Ticket(1, "invalid", DateTime.UtcNow), Ticket(2, "valid", DateTime.UtcNow));
        var result = await CreateService(db, id => id == 1 ? Prediction(value) : Prediction(4f)).GetAsync();
        Assert.Equal(1, result.Kpis.TicketsAnalyzed);
        Assert.Equal(4d, result.Kpis.AveragePredictedSatisfaction);
    }

    [Fact]
    public async Task MeanGap_UsesRecentRecordedNotesFromClosedTickets()
    {
        await using var db = CreateDatabase();
        await AddTicketsAsync(db,
            Ticket(1, "current", DateTime.UtcNow),
            Ticket(2, "historical", DateTime.UtcNow.AddMonths(-1), TicketStatus.Clos, 2));
        var result = await CreateService(db, _ => Prediction(4f, 2)).GetAsync();
        Assert.Equal(2d, result.Kpis.MeanSatisfactionGap);
    }

    [Fact]
    public async Task Dashboard_ForecastsFromCompleteMonthsAndKeepsCurrentMonthNotesSeparate()
    {
        await using var db = CreateDatabase();
        var now = DateTime.UtcNow;
        var currentMonthStart = ReportPeriodHelper.ResolveTunisMonthStartUtc(now);
        var tickets = Enumerable.Range(1, 12)
            .Select(monthOffset => Ticket(
                monthOffset,
                $"historical-{monthOffset}",
                currentMonthStart.AddMonths(-monthOffset).AddDays(5),
                TicketStatus.Clos,
                monthOffset % 5 + 1))
            .Append(Ticket(
                13,
                "current-month-closed",
                now.AddHours(-2),
                TicketStatus.Clos,
                5))
            .Append(Ticket(
                14,
                "invalid-note-in-previous-month",
                currentMonthStart.AddMonths(-1).AddDays(6),
                TicketStatus.Clos,
                6))
            .ToArray();
        await AddTicketsAsync(db, tickets);

        var result = await CreateService(db, _ => Prediction(4f)).GetAsync();

        Assert.True(result.MonthlyForecast.IsAvailable);
        Assert.Equal(
            ReportPeriodHelper.ResolveTunisMonth(
                ReportPeriodHelper.AddTunisMonthsUtc(currentMonthStart, -1)).ToString("yyyy-MM"),
            result.MonthlyForecast.LastObservedMonth);
        Assert.Equal(new[] { "MovingAverage3", "RecencyWeightedMovingAverage3" },
            result.MonthlyForecast.Points.Select(point => point.Method));
        Assert.Equal(new[] { 1, 2 }, result.MonthlyForecast.Points.Select(point => point.Horizon));
        Assert.Equal(ReportPeriodHelper.ResolveTunisMonth(currentMonthStart).ToString("yyyy-MM"),
            result.MonthlyForecast.Points[0].Month);
        Assert.Equal(
            ReportPeriodHelper.ResolveTunisMonth(
                ReportPeriodHelper.AddTunisMonthsUtc(currentMonthStart, 1)).ToString("yyyy-MM"),
            result.MonthlyForecast.Points[1].Month);
        Assert.Equal(3d, result.MonthlyForecast.Points[0].Value);
        var previousMonth = result.ActualVsPredicted.Single(point =>
            point.Period == ReportPeriodHelper.ResolveTunisMonth(
                ReportPeriodHelper.AddTunisMonthsUtc(currentMonthStart, -1)).ToString("yyyy-MM"));
        Assert.Equal(2d, previousMonth.Actual);
        Assert.Equal(1, previousMonth.ActualCount);
        Assert.NotNull(result.CurrentMonthRecordedObservation);
        Assert.Equal(1, result.CurrentMonthRecordedObservation.Count);
        Assert.All(result.ActualVsPredicted.Where(point => point.Actual.HasValue), point =>
            Assert.Matches(@"^\d{4}-\d{2}$", point.Period));
        Assert.DoesNotContain(result.ActualVsPredicted, point =>
            point.Period == ReportPeriodHelper.ResolveTunisMonth(currentMonthStart).ToString("yyyy-MM"));
    }

    [Fact]
    public async Task Dashboard_ReportsOutOfRangeCurrentMonthNotesWithoutAveragingThem()
    {
        await using var db = CreateDatabase();
        await AddTicketsAsync(db,
            Ticket(1, "invalid current-month note", DateTime.UtcNow.AddHours(-2), TicketStatus.Clos, 6));

        var result = await CreateService(db, _ => Prediction(4f)).GetAsync();

        Assert.NotNull(result.CurrentMonthRecordedObservation);
        Assert.False(result.CurrentMonthRecordedObservation.IsAvailable);
        Assert.Null(result.CurrentMonthRecordedObservation.Average);
        Assert.Contains("hors de l'échelle", result.CurrentMonthRecordedObservation.UnavailableReason);
    }

    [Theory]
    [InlineData(3.10f, "Improving")]
    [InlineData(2.94f, "Declining")]
    [InlineData(3.03f, "Stable")]
    [InlineData(3.05f, "Stable")]
    [InlineData(3.06f, "Improving")]
    public async Task Trend_ComparesCurrentPredictionsWithRecordedNotes(
        float currentPrediction,
        string expectedTrend)
    {
        await using var db = CreateDatabase();
        var now = DateTime.UtcNow;
        await AddTicketsAsync(db,
            Ticket(1, "current", now, TicketStatus.Ouvert),
            Ticket(2, "previous", now.AddMonths(-1), TicketStatus.Clos, 3));
        var result = await CreateService(db, _ => Prediction(currentPrediction)).GetAsync();
        Assert.Equal(expectedTrend, result.Kpis.Trend);
    }

    private static SatisfactionDashboardService CreateService(
        AppDbContext db,
        FakePredictionService predictionService)
    {
        return new SatisfactionDashboardService(
            db,
            predictionService,
            NullLogger<SatisfactionDashboardService>.Instance);
    }

    private static SatisfactionDashboardService CreateService(
        AppDbContext db,
        Func<int, SatisfactionPredictionResponse> predictionFactory) =>
        CreateService(db, new FakePredictionService(predictionFactory));

    private static AppDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var db = new AppDbContext(options);
        db.Companies.AddRange(
            new Companies { Id = 1, RaisonSociale = "Client test" },
            new Companies { Id = 2, RaisonSociale = "Client cible" });
        db.SaveChanges();
        return db;
    }

    private static async Task AddTicketsAsync(AppDbContext db, params Ticket[] tickets)
    {
        await db.Tickets.AddRangeAsync(tickets);
        await db.SaveChangesAsync();
    }

    private static Ticket Ticket(
        int id,
        string title,
        DateTime date,
        TicketStatus status = TicketStatus.Ouvert,
        int? note = null,
        int category = 1,
        TicketPriority priority = TicketPriority.Medium,
        int clientId = 1,
        int? agentId = null)
        => new()
        {
            Id = id,
            Titre = title,
            Description = title,
            CategorieId = category,
            Priorite = priority,
            ClientId = clientId,
            AgentPrincipalId = agentId,
            DateCreation = date,
            DateFermeture = status == TicketStatus.Clos ? date.AddHours(1) : null,
            Statut = status,
            Note = note
        };

    private static SatisfactionPredictionResponse Prediction(float value, int? actual = null, float? raw = null)
        => new()
        {
            NotePredite = value,
            RawNotePredite = raw ?? value,
            NoteReelle = actual,
            Niveau = value is >= 1f and <= 5f
                ? SatisfactionLevelClassifier.Classify(value)
                : NiveauSatisfaction.Neutre
        };

    private sealed class FakePredictionService : ISatisfactionPredictionService
    {
        private readonly Func<int, SatisfactionPredictionResponse> _factory;
        public int CallCount { get; private set; }

        public FakePredictionService(Func<int, SatisfactionPredictionResponse> factory)
        {
            _factory = factory;
        }

        public Task<SatisfactionPredictionResponse> PredictAsync(Ticket ticket) =>
            Task.FromResult(_factory(ticket.Id));

        public Task<SatisfactionPredictionResponse> PredictAtAsync(Ticket ticket, DateTime asOfUtc) =>
            Execute(ticket);

        private Task<SatisfactionPredictionResponse> Execute(Ticket ticket)
        {
            CallCount++;
            return Task.FromResult(_factory(ticket.Id));
        }

    }
}
