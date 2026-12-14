using Microsoft.EntityFrameworkCore;
using SmartTickets.Core.DTOs.Analytics;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Core.Interfaces;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.Services;
using Microsoft.Extensions.Internal;
using Microsoft.Extensions.Caching.Memory;
using Moq;
using SmartTickets.ML.DTOs;
using SmartTickets.ML.Exceptions;
using SmartTickets.ML.Interfaces;

namespace SmartTickets.Tests.Analytics;

public sealed class AnalyticsServiceTests
{
    [Fact]
    public async Task Dashboard_CoalescesConcurrentRequestsAcrossServiceScopes()
    {
        await using var db = CreateContext();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var summaryStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var summaryResult = new TaskCompletionSource<AnalyticsReportSummaryDto>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var dataQueryService = new Mock<IReportDataQueryService>();
        dataQueryService
            .Setup(service => service.GetAnalyticsSummaryAsync(
                It.IsAny<SmartTickets.Core.DTOs.Report.ReportRequestDto>(),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                summaryStarted.TrySetResult();
                return summaryResult.Task;
            });

        var request = new AnalyticsDashboardRequest();
        var firstRequest = new AnalyticsService(db, dataQueryService.Object, cache)
            .GetDashboardAsync(request);
        await summaryStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var secondRequest = new AnalyticsService(db, dataQueryService.Object, cache)
            .GetDashboardAsync(new AnalyticsDashboardRequest());
        summaryResult.SetResult(new AnalyticsReportSummaryDto());

        var results = await Task.WhenAll(firstRequest, secondRequest);

        Assert.Same(results[0], results[1]);
        dataQueryService.Verify(service => service.GetAnalyticsSummaryAsync(
            It.IsAny<SmartTickets.Core.DTOs.Report.ReportRequestDto>(),
            It.IsAny<DateTime>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Dashboard_UsesProjectActiveStatuses_AndKnownZeroEnumValues()
    {
        await using var db = CreateContext();
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Nouveau, DateTime.UtcNow.AddDays(-2)),
            Ticket(2, TicketStatus.Clos, DateTime.UtcNow.AddDays(-3), DateTime.UtcNow.AddDays(-1), 99),
            Ticket(3, TicketStatus.Rejete, DateTime.UtcNow.AddDays(-4)));
        await db.SaveChangesAsync();

        var response = await new AnalyticsService(db).GetDashboardAsync(new AnalyticsDashboardRequest());

        Assert.Equal(1, response.Kpis.Active);
        Assert.Equal(1, response.Kpis.Closed);
        Assert.Equal(1, response.Kpis.AssignedActive);
        Assert.InRange(response.Kpis.ResolutionMedianMinutes!.Value, 2879.9, 2880.1);
        Assert.NotNull(response.Kpis.AgingMedianDays);
        Assert.Contains(response.Distribution.Items, item => item.Label == nameof(TicketStatus.Reserve) && item.Count == 0);
        Assert.Equal(1, response.Aging.Count);
    }

    [Fact]
    public async Task Dashboard_SeparatesCurrentActiveFromFutureScheduledTickets()
    {
        await using var db = CreateContext();
        var now = DateTime.UtcNow;
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Ouvert, now.AddHours(-1)),
            Ticket(2, TicketStatus.Nouveau, now.AddDays(1)));
        await db.SaveChangesAsync();

        var response = await new AnalyticsService(db).GetDashboardAsync(new AnalyticsDashboardRequest());

        Assert.Equal(1, response.Kpis.Total);
        Assert.Equal(1, response.Kpis.Active);
        Assert.Equal(1, response.Kpis.FutureScheduled);
        Assert.Equal(0, response.Distribution.Items.Single(item =>
            item.Label == nameof(TicketStatus.Nouveau)).Count);
    }

    [Fact]
    public async Task Dashboard_CohortClosureUsesCreationCohortAndFutureExclusion()
    {
        await using var db = CreateContext();
        var now = new DateTime(2026, 11, 21, 12, 0, 0, DateTimeKind.Utc);
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Clos, new DateTime(2026, 8, 5, 0, 0, 0, DateTimeKind.Utc),
                new DateTime(2026, 9, 5, 0, 0, 0, DateTimeKind.Utc), 60),
            Ticket(2, TicketStatus.Clos, new DateTime(2026, 9, 5, 0, 0, 0, DateTimeKind.Utc),
                new DateTime(2026, 11, 2, 0, 0, 0, DateTimeKind.Utc), 60),
            Ticket(3, TicketStatus.Ouvert, new DateTime(2026, 10, 5, 0, 0, 0, DateTimeKind.Utc)),
            Ticket(4, TicketStatus.Clos, new DateTime(2026, 12, 5, 0, 0, 0, DateTimeKind.Utc),
                new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc), 60));
        await db.SaveChangesAsync();

        var response = await new AnalyticsService(db).GetDashboardAsync(new AnalyticsDashboardRequest
        {
            From = new DateTime(2026, 8, 1, 0, 0, 0, DateTimeKind.Utc),
            To = new DateTime(2026, 10, 31, 0, 0, 0, DateTimeKind.Utc),
            Timezone = "UTC",
            Granularity = "month"
        });

        Assert.Equal(3, response.Kpis.Total);
        Assert.Equal(33.33333333333333d, response.Kpis.ClosureRate!.Value, 5);
    }

    [Fact]
    public async Task Dashboard_StatusDistributionIncludesDueAndPastOpenTicketsButExcludesFutureOnes()
    {
        await using var db = CreateContext();
        var now = DateTime.UtcNow;
        var closedCreation = now.AddDays(-2);
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Ouvert, now.AddHours(-1)),
            Ticket(2, TicketStatus.Ouvert, now),
            Ticket(3, TicketStatus.Ouvert, now.AddHours(1)),
            Ticket(4, TicketStatus.Clos, closedCreation, closedCreation.AddHours(2), 99));
        await db.SaveChangesAsync();

        var response = await new AnalyticsService(db).GetDashboardAsync(new AnalyticsDashboardRequest());

        Assert.Equal(2, response.Kpis.Active);
        Assert.Equal(1, response.Kpis.FutureScheduled);
        Assert.Equal(1, response.Kpis.Closed);
        Assert.Equal(120d, response.Kpis.ResolutionMedianMinutes);
        Assert.Equal(2, response.Distribution.Items.Single(item =>
            item.Label == nameof(TicketStatus.Ouvert)).Count);
        Assert.Equal(1, response.Distribution.Items.Single(item =>
            item.Label == nameof(TicketStatus.Clos)).Count);
    }

    [Fact]
    public async Task Dashboard_UsesOneReferenceForFutureExclusionAcrossKpisDistributionsAndTopN()
    {
        await using var db = CreateContext();
        var referenceTime = Utc(2026, 3, 10, 12);
        var beforeReference = Ticket(1, TicketStatus.Ouvert, referenceTime.AddTicks(-1));
        var atReference = Ticket(2, TicketStatus.Nouveau, referenceTime);
        atReference.ClientId = 2;
        atReference.AgentPrincipalId = 2;
        atReference.CategorieId = (int)TicketCategory.Developpement;
        atReference.Priorite = TicketPriority.Critical;
        var afterReference = Ticket(3, TicketStatus.EnAttente, referenceTime.AddTicks(1));
        afterReference.ClientId = 3;
        afterReference.AgentPrincipalId = 3;
        afterReference.CategorieId = (int)TicketCategory.Infrastructure;
        afterReference.Priorite = TicketPriority.Critical;
        db.Companies.AddRange(
            new Companies { Id = 1, RaisonSociale = "Client 1" },
            new Companies { Id = 2, RaisonSociale = "Client 2" },
            new Companies { Id = 3, RaisonSociale = "Future client" });
        db.Tickets.AddRange(beforeReference, atReference, afterReference);
        await db.SaveChangesAsync();

        var response = await new AnalyticsService(
                db,
                timeProvider: new FixedTimeProvider(referenceTime))
            .GetDashboardAsync(new AnalyticsDashboardRequest
            {
                TopN = 1,
                IncludeOthers = true
            });

        Assert.Equal(referenceTime, response.Metadata.ReferenceTime);
        Assert.Equal(2, response.Kpis.Total);
        Assert.Equal(2, response.Kpis.Active);
        Assert.Equal(1, response.Kpis.FutureScheduled);

        Assert.Equal(2, response.Distributions["status"].Items.Sum(item => item.Count));
        Assert.Equal(2, response.Distributions["priority"].Items.Sum(item => item.Count));
        Assert.Equal(100d, response.Distributions["priority"].Items.Sum(item => item.Percentage), 5);
        Assert.Equal(1, response.Distributions["priority"].Items.Single(item =>
            item.Label == nameof(TicketPriority.Critical)).Count);
        Assert.Equal(2, response.Distributions["category"].Items.Sum(item => item.Count));
        Assert.Equal(100d, response.Distributions["category"].Items.Sum(item => item.Percentage), 5);
        Assert.Equal(0, response.Distributions["category"].Items.Single(item =>
            item.Label == nameof(TicketCategory.Infrastructure)).Count);

        Assert.Equal(2, response.CategoryPriority.Cells.Sum(cell => cell.Count));
        Assert.Equal(2, Assert.Single(response.Flow).CreatedCount);
        Assert.Equal(2, response.Clients.TotalEligible);
        Assert.Single(response.Clients.Items);
        Assert.Equal(1, response.Clients.OthersCount);
    }

    [Fact]
    public async Task Dashboard_SeparatesCurrentActiveWorkloadFromObservedPeriodClosuresByAgent()
    {
        await using var db = CreateContext();
        var referenceTime = Utc(2026, 3, 20, 12);
        var agents = new[]
        {
            new Agent
            {
                Id = 1, Prenom = "Ada", Nom = "Lovelace", Email = "ada@example.test",
                Telephone = "000", Role = "Agent", Poste = "Support", Departement = "Helpdesk"
            },
            new Agent
            {
                Id = 2, Prenom = "Grace", Nom = "Hopper", Email = "grace@example.test",
                Telephone = "000", Role = "Agent", Poste = "Support", Departement = "Helpdesk"
            },
            new Agent
            {
                Id = 3, Prenom = "Linus", Nom = "Torvalds", Email = "linus@example.test",
                Telephone = "000", Role = "Agent", Poste = "Support", Departement = "Helpdesk"
            }
        };
        db.Agents.AddRange(agents);
        db.Companies.Add(new Companies { Id = 1, RaisonSociale = "Analytics client" });

        var activeOutsidePeriod = Ticket(1, TicketStatus.Ouvert, referenceTime.AddDays(-40));
        activeOutsidePeriod.AgentPrincipalId = 1;
        var closedOnly = Ticket(2, TicketStatus.Clos, referenceTime.AddDays(-10), referenceTime.AddDays(-5), 60);
        closedOnly.AgentPrincipalId = 2;
        var closedAfterReference = Ticket(3, TicketStatus.Clos, referenceTime.AddDays(-9), referenceTime.AddDays(1), 60);
        closedAfterReference.AgentPrincipalId = 2;
        var activeAndClosed = Ticket(4, TicketStatus.Ouvert, referenceTime.AddDays(-4));
        activeAndClosed.AgentPrincipalId = 3;
        var closedForActiveAgent = Ticket(5, TicketStatus.Clos, referenceTime.AddDays(-6), referenceTime.AddDays(-2), 60);
        closedForActiveAgent.AgentPrincipalId = 3;
        var createdAfterReference = Ticket(6, TicketStatus.Ouvert, referenceTime.AddDays(1));
        createdAfterReference.AgentPrincipalId = 1;
        db.Tickets.AddRange(
            activeOutsidePeriod,
            closedOnly,
            closedAfterReference,
            activeAndClosed,
            closedForActiveAgent,
            createdAfterReference);
        await db.SaveChangesAsync();

        var response = await new AnalyticsService(
                db,
                new ReportDataQueryService(db),
                timeProvider: new FixedTimeProvider(referenceTime))
            .GetDashboardAsync(new AnalyticsDashboardRequest
            {
                From = Utc(2026, 3, 1),
                To = Utc(2026, 3, 31),
                Timezone = "UTC",
                Granularity = "month"
            });

        var activeOnly = Assert.Single(response.Workload.Agents, item => item.AgentId == 1);
        var activeAgentRow = Assert.Single(response.Workload.Agents, item => item.AgentId == 3);
        Assert.Equal(1, activeOnly.Count);
        Assert.Equal(1, activeAgentRow.Count);
        Assert.DoesNotContain(response.Workload.Agents, item => item.AgentId == 2);

        Assert.NotNull(response.Report);
        var report = response.Report!;
        Assert.DoesNotContain(report.Workload.Agents, item => item.AgentId == 1);
        var closedOnlyAgent = Assert.Single(report.Workload.Agents, item => item.AgentId == 2);
        var mixedAgent = Assert.Single(report.Workload.Agents, item => item.AgentId == 3);
        Assert.Equal(0, closedOnlyAgent.ActiveTickets);
        Assert.Equal(1, closedOnlyAgent.ClosedTickets);
        Assert.Equal(1, mixedAgent.ActiveTickets);
        Assert.Equal(1, mixedAgent.ClosedTickets);
    }

    [Fact]
    public async Task Dashboard_StatusFilterKeepsItsMatchingWorkloadSeries()
    {
        await using var db = CreateContext();
        var referenceTime = Utc(2026, 3, 20, 12);
        db.Agents.AddRange(
            new Agent
            {
                Id = 1, Prenom = "Ada", Nom = "Lovelace", Email = "ada@example.test",
                Telephone = "000", Role = "Agent", Poste = "Support", Departement = "Helpdesk"
            },
            new Agent
            {
                Id = 2, Prenom = "Grace", Nom = "Hopper", Email = "grace@example.test",
                Telephone = "000", Role = "Agent", Poste = "Support", Departement = "Helpdesk"
            });
        db.Companies.Add(new Companies { Id = 1, RaisonSociale = "Analytics client" });

        var activeTicket = Ticket(1, TicketStatus.Ouvert, referenceTime.AddDays(-2));
        activeTicket.AgentPrincipalId = 1;
        var closedForActiveAgent = Ticket(
            2,
            TicketStatus.Clos,
            referenceTime.AddDays(-4),
            referenceTime.AddDays(-1),
            60);
        closedForActiveAgent.AgentPrincipalId = 1;
        var closedOnlyTicket = Ticket(
            3,
            TicketStatus.Clos,
            referenceTime.AddDays(-3),
            referenceTime.AddDays(-2),
            60);
        closedOnlyTicket.AgentPrincipalId = 2;
        db.Tickets.AddRange(activeTicket, closedForActiveAgent, closedOnlyTicket);
        await db.SaveChangesAsync();

        var service = new AnalyticsService(
            db,
            new ReportDataQueryService(db),
            timeProvider: new FixedTimeProvider(referenceTime));

        var closedOnlyResponse = await service.GetDashboardAsync(new AnalyticsDashboardRequest
        {
            From = Utc(2026, 3, 1),
            To = Utc(2026, 3, 31),
            Granularity = "month",
            Timezone = "UTC",
            Status = [TicketStatus.Clos]
        });

        Assert.Empty(closedOnlyResponse.Workload.Agents);
        Assert.NotNull(closedOnlyResponse.Report);
        Assert.Equal(2, closedOnlyResponse.Report!.Workload.Agents.Sum(item => item.ClosedTickets));
        Assert.Contains(closedOnlyResponse.Report.Workload.Agents, item =>
            item.AgentId == 2 && item.ActiveTickets == 0 && item.ClosedTickets == 1);

        var activeOnlyResponse = await service.GetDashboardAsync(new AnalyticsDashboardRequest
        {
            From = Utc(2026, 3, 1),
            To = Utc(2026, 3, 31),
            Granularity = "month",
            Timezone = "UTC",
            Status = [TicketStatus.Ouvert]
        });

        var activeWorkload = Assert.Single(activeOnlyResponse.Workload.Agents);
        Assert.Equal(1, activeWorkload.AgentId);
        Assert.Equal(1, activeWorkload.Count);
        Assert.NotNull(activeOnlyResponse.Report);
        Assert.Equal(0, activeOnlyResponse.Report!.Workload.Agents.Sum(item => item.ClosedTickets));
    }

    [Fact]
    public async Task Dashboard_ExcludesFutureClosureEventsFromClosureAndResolutionStatistics()
    {
        await using var db = CreateContext();
        var referenceTime = Utc(2026, 3, 10, 12);
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Clos, referenceTime.AddHours(-2), referenceTime.AddTicks(1), 120),
            Ticket(2, TicketStatus.Clos, referenceTime.AddTicks(1), referenceTime.AddHours(1), 60));
        await db.SaveChangesAsync();

        var response = await new AnalyticsService(
                db,
                timeProvider: new FixedTimeProvider(referenceTime))
            .GetDashboardAsync(new AnalyticsDashboardRequest { Timezone = "UTC" });

        Assert.Equal(1, response.Kpis.Total);
        Assert.Equal(0, response.Kpis.Closed);
        Assert.Equal(0d, response.Kpis.ClosureRate);
        Assert.Null(response.Kpis.ResolutionMedianMinutes);
        Assert.Empty(response.Resolution);
        var flow = Assert.Single(response.Flow);
        Assert.Equal(1, flow.CreatedCount);
        Assert.Equal(0, flow.ClosedCount);
    }

    [Fact]
    public async Task Dashboard_TunisDateRangeUsesUtcHalfOpenBoundariesAtDateTimePrecision()
    {
        await using var db = CreateContext();
        var referenceTime = Utc(2026, 3, 10, 12);
        var fromUtc = Utc(2026, 2, 28, 23);
        var toUtc = Utc(2026, 3, 3, 23);
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Ouvert, fromUtc.AddTicks(-1)),
            Ticket(2, TicketStatus.Ouvert, fromUtc),
            Ticket(3, TicketStatus.Ouvert, toUtc.AddTicks(-1)),
            Ticket(4, TicketStatus.Ouvert, toUtc));
        await db.SaveChangesAsync();

        var response = await new AnalyticsService(
                db,
                timeProvider: new FixedTimeProvider(referenceTime))
            .GetDashboardAsync(new AnalyticsDashboardRequest
            {
                From = new DateTime(2026, 3, 1),
                To = new DateTime(2026, 3, 3),
                Timezone = "Africa/Tunis",
                Granularity = "month"
            });

        Assert.Equal(fromUtc, response.Metadata.From);
        Assert.Equal(toUtc, response.Metadata.To);
        Assert.Equal(2, response.Kpis.Total);
        Assert.Equal(2, response.Flow.Sum(period => period.CreatedCount));
        Assert.Equal(4, response.Distributions["status"].Items.Sum(item => item.Count));
    }

    [Fact]
    public async Task Dashboard_ToOnlyRangeIncludesEventsBeforeTheSelectedEnd()
    {
        await using var db = CreateContext();
        var referenceTime = Utc(2026, 4, 15, 12);
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Nouveau, Utc(2026, 3, 15)),
            Ticket(2, TicketStatus.Nouveau, Utc(2026, 4, 1)),
            Ticket(3, TicketStatus.Nouveau, referenceTime.AddTicks(1)));
        await db.SaveChangesAsync();

        var response = await new AnalyticsService(
                db,
                timeProvider: new FixedTimeProvider(referenceTime))
            .GetDashboardAsync(new AnalyticsDashboardRequest
            {
                To = Utc(2026, 3, 31),
                Granularity = "month",
                Timezone = "UTC"
            });

        Assert.Null(response.Metadata.From);
        Assert.Equal(Utc(2026, 4, 1), response.Metadata.To);
        Assert.Equal(1, response.Kpis.Total);
        Assert.Equal(1, response.Flow.Sum(period => period.CreatedCount));
    }

    [Fact]
    public async Task Dashboard_EmptyAndFutureOnlyPopulationsDoNotInventValues()
    {
        var referenceTime = Utc(2026, 3, 10, 12);
        await using var emptyDb = CreateContext();
        var emptyResponse = await new AnalyticsService(
                emptyDb,
                timeProvider: new FixedTimeProvider(referenceTime))
            .GetDashboardAsync(new AnalyticsDashboardRequest { Timezone = "UTC" });
        AssertNoCurrentPopulation(emptyResponse, expectedFutureScheduled: 0);

        await using var futureDb = CreateContext();
        futureDb.Tickets.Add(Ticket(
            1,
            TicketStatus.Nouveau,
            referenceTime.AddTicks(1)));
        await futureDb.SaveChangesAsync();

        var futureResponse = await new AnalyticsService(
                futureDb,
                timeProvider: new FixedTimeProvider(referenceTime))
            .GetDashboardAsync(new AnalyticsDashboardRequest { Timezone = "UTC" });
        AssertNoCurrentPopulation(futureResponse, expectedFutureScheduled: 1);
    }

    [Fact]
    public async Task SlaRiskTrend_ExcludesFutureTicketsFromEligibleAndPredictionFailureCounts()
    {
        await using var db = CreateContext();
        var now = DateTime.UtcNow;
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Test company",
            MaxHeuresTraitementTicket = 24m
        });
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Ouvert, now.AddHours(-1)),
            Ticket(2, TicketStatus.Ouvert, now.AddDays(1)),
            Ticket(3, TicketStatus.Ouvert, now.AddHours(-2)));
        await db.SaveChangesAsync();

        var predictionService = new Mock<ISlaPredictionService>();
        predictionService
            .Setup(service => service.PredictAtAsync(
                It.Is<Ticket>(ticket => ticket.Id == 1),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SlaPredictionResponse
            {
                ProbabiliteDepassement = 0.1f,
                NiveauRisque = NiveauRisque.Faible,
                SlaDepassePredite = false
            });
        predictionService
            .Setup(service => service.PredictAtAsync(
                It.Is<Ticket>(ticket => ticket.Id == 3),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new MlPredictionException("prediction failed"));

        var response = await new SlaRiskTrendService(db, predictionService.Object).GetAsync();

        Assert.Equal(2, response.CurrentEligibleCount);
        Assert.Equal(1, response.CurrentPredictionsSucceeded);
        Assert.Equal(1, response.CurrentPredictionsFailed);
        Assert.Equal("Partial", response.PredictionStatus);
        predictionService.Verify(service => service.PredictAtAsync(
            It.Is<Ticket>(ticket => ticket.Id == 2),
            It.IsAny<DateTime>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SlaRiskTrend_ExcludesNonPredictionStatusesFromCurrentRiskDenominator()
    {
        await using var db = CreateContext();
        var now = DateTime.UtcNow;
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Test company",
            MaxHeuresTraitementTicket = 24m
        });
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Ouvert, now.AddHours(-1)),
            Ticket(2, TicketStatus.Ouvert, now.AddHours(-2)),
            Ticket(3, TicketStatus.Ouvert, now.AddHours(-3)));
        await db.SaveChangesAsync();

        var predictionService = new Mock<ISlaPredictionService>();
        predictionService
            .Setup(service => service.PredictAtAsync(
                It.Is<Ticket>(ticket => ticket.Id == 1),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SlaPredictionResponse
            {
                StatutPrediction = SlaPredictionStatuses.AlreadyOverdue
            });
        predictionService
            .Setup(service => service.PredictAtAsync(
                It.Is<Ticket>(ticket => ticket.Id == 2),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SlaPredictionResponse
            {
                StatutPrediction = SlaPredictionStatuses.OutOfDomain
            });
        predictionService
            .Setup(service => service.PredictAtAsync(
                It.Is<Ticket>(ticket => ticket.Id == 3),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SlaPredictionResponse
            {
                StatutPrediction = SlaPredictionStatuses.FutureBreachRisk,
                ProbabiliteDepassement = 0.2f,
                NiveauRisque = NiveauRisque.Faible,
                SlaDepassePredite = false
            });

        var response = await new SlaRiskTrendService(db, predictionService.Object).GetAsync();

        Assert.Equal(3, response.CurrentEligibleCount);
        Assert.Equal(1, response.CurrentPredictionsSucceeded);
        Assert.Equal(0, response.CurrentPredictionsFailed);
        Assert.Equal(2, response.CurrentPredictionsUnavailable);
        Assert.Equal(0d, response.CurrentRisk);
        Assert.Equal("Partial", response.PredictionStatus);
        var currentPoint = Assert.Single(response.Points, point => point.DataType == "CurrentPredicted");
        Assert.Equal(1, currentPoint.TotalCount);
        Assert.Equal(2, currentPoint.PredictionsUnavailable);
    }

    [Fact]
    public async Task SlaRiskTrend_PropagatesCancellationTokenToPrediction()
    {
        await using var db = CreateContext();
        var now = DateTime.UtcNow;
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Test company",
            MaxHeuresTraitementTicket = 24m
        });
        db.Tickets.Add(Ticket(1, TicketStatus.Ouvert, now.AddHours(-1)));
        await db.SaveChangesAsync();

        using var cancellation = new CancellationTokenSource();
        var predictionService = new Mock<ISlaPredictionService>();
        predictionService
            .Setup(service => service.PredictAtAsync(
                It.IsAny<Ticket>(),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .Returns((Ticket _, DateTime _, CancellationToken token) =>
            {
                cancellation.Cancel();
                return Task.FromCanceled<SlaPredictionResponse>(token);
            });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new SlaRiskTrendService(db, predictionService.Object).GetAsync(cancellation.Token));
        predictionService.Verify(service => service.PredictAtAsync(
            It.IsAny<Ticket>(),
            It.IsAny<DateTime>(),
            cancellation.Token), Times.Once);
    }

    [Fact]
    public async Task SlaRiskTrend_AllFutureTicketsReturnsUnavailableCurrentRisk()
    {
        await using var db = CreateContext();
        db.Tickets.Add(Ticket(1, TicketStatus.Ouvert, DateTime.UtcNow.AddDays(1)));
        await db.SaveChangesAsync();
        var predictionService = new Mock<ISlaPredictionService>();

        var response = await new SlaRiskTrendService(db, predictionService.Object).GetAsync();

        Assert.Equal(0, response.CurrentEligibleCount);
        Assert.Equal(0, response.CurrentPredictionsSucceeded);
        Assert.Null(response.CurrentRisk);
        Assert.Equal("NoValidData", response.PredictionStatus);
        var currentPoint = Assert.Single(response.Points, point => point.DataType == "CurrentPredicted");
        Assert.Equal(0, currentPoint.TotalCount);
        Assert.Null(currentPoint.Risk);
        predictionService.Verify(service => service.PredictAtAsync(
            It.IsAny<Ticket>(),
            It.IsAny<DateTime>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SlaRiskTrend_UsesTunisMonthBoundariesAndOneAsOfReference()
    {
        await using var db = CreateContext();
        var reference = Utc(2026, 3, 15, 12);
        var monthBoundary = Utc(2026, 3, 1).AddHours(-1);
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Test company",
            MaxHeuresTraitementTicket = 1m
        });
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Clos, monthBoundary.AddDays(-2), monthBoundary.AddTicks(-1), 61),
            Ticket(2, TicketStatus.Clos, monthBoundary.AddDays(-2), monthBoundary, 61),
            Ticket(3, TicketStatus.Clos, monthBoundary.AddDays(-2), monthBoundary.AddTicks(1), 61),
            Ticket(4, TicketStatus.Clos, reference.AddDays(-2), reference, 61),
            Ticket(5, TicketStatus.Clos, reference.AddDays(-2), reference.AddTicks(1), 61),
            Ticket(6, TicketStatus.Clos, reference.AddTicks(1), monthBoundary.AddDays(-1), 61),
            Ticket(7, TicketStatus.Ouvert, reference.AddTicks(-1)),
            Ticket(8, TicketStatus.Ouvert, reference),
            Ticket(9, TicketStatus.Ouvert, reference.AddTicks(1)));
        await db.SaveChangesAsync();

        var timeProvider = new FixedTimeProvider(reference);
        var predictionReferences = new List<DateTime>();
        var predictionService = new Mock<ISlaPredictionService>();
        predictionService
            .Setup(service => service.PredictAtAsync(
                It.IsAny<Ticket>(),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .Callback<Ticket, DateTime, CancellationToken>((_, asOf, _) =>
                predictionReferences.Add(asOf))
            .ReturnsAsync(new SlaPredictionResponse
            {
                StatutPrediction = SlaPredictionStatuses.FutureBreachRisk,
                ProbabiliteDepassement = 0.8f,
                NiveauRisque = NiveauRisque.Eleve,
                SlaDepassePredite = true
            });

        var response = await new SlaRiskTrendService(
            db,
            predictionService.Object,
            timeProvider).GetAsync();

        Assert.Equal(1, timeProvider.GetUtcNowCallCount);
        Assert.Equal(2, response.CurrentEligibleCount);
        Assert.Equal(2, predictionReferences.Count);
        Assert.All(predictionReferences, asOf => Assert.Equal(reference, asOf));
        predictionService.Verify(service => service.PredictAtAsync(
            It.Is<Ticket>(ticket => ticket.Id == 9),
            It.IsAny<DateTime>(),
            It.IsAny<CancellationToken>()), Times.Never);

        var historicalPoint = Assert.Single(
            response.Points,
            point => point.DataType == "HistoricalActual");
        Assert.Equal("2026-02", historicalPoint.Period);
        Assert.Equal(1, historicalPoint.TotalCount);
        Assert.Equal(1, historicalPoint.BreachCount);

        var currentPoint = Assert.Single(
            response.Points,
            point => point.DataType == "CurrentPredicted");
        Assert.Equal("2026-03", currentPoint.Period);
        Assert.Equal(2, currentPoint.TotalCount);
        Assert.Equal(2, currentPoint.BreachCount);
        Assert.DoesNotContain(
            response.Points,
            point => point.DataType == "HistoricalActual" && point.Period == "2026-03");
    }

    [Fact]
    public async Task SlaRiskTrend_GroupsClosuresByTunisMonthAcrossYearBoundary()
    {
        await using var db = CreateContext();
        var asOf = Utc(2027, 1, 1).AddMinutes(30);
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Test company",
            MaxHeuresTraitementTicket = 24m
        });
        var decemberClosure = new DateTime(2026, 12, 31, 22, 59, 59, DateTimeKind.Utc);
        var januaryBoundaryClosure = Utc(2026, 12, 31, 23);
        var priorJanuaryClosure = Utc(2025, 12, 31, 23);
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Clos, decemberClosure.AddHours(-1), decemberClosure, 1500),
            Ticket(2, TicketStatus.Clos, januaryBoundaryClosure.AddHours(-1), januaryBoundaryClosure, 500),
            Ticket(3, TicketStatus.Clos, priorJanuaryClosure.AddHours(-1), priorJanuaryClosure, 500));
        await db.SaveChangesAsync();

        var response = await new SlaRiskTrendService(
            db,
            Mock.Of<ISlaPredictionService>(),
            new FixedTimeProvider(asOf)).GetAsync();

        var decemberPoint = Assert.Single(response.Points, point =>
            point.DataType == "HistoricalActual" && point.Period == "2026-12");
        Assert.Equal(1, decemberPoint.TotalCount);
        Assert.Equal(1, decemberPoint.BreachCount);
        var priorJanuaryPoint = Assert.Single(response.Points, point =>
            point.DataType == "HistoricalActual" && point.Period == "2026-01");
        Assert.Equal(1, priorJanuaryPoint.TotalCount);
        Assert.Equal(0, priorJanuaryPoint.BreachCount);
        Assert.Contains(response.Points, point =>
            point.DataType == "CurrentPredicted" && point.Period == "2027-01");
        Assert.DoesNotContain(response.Points, point =>
            point.DataType == "HistoricalActual" && point.Period == "2027-01");
    }

    [Fact]
    public async Task Flow_FiltersCreatedAndClosedEventsByTheirOwnDates()
    {
        await using var db = CreateContext();
        var from = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var to = new DateTime(2025, 1, 31, 23, 59, 59, DateTimeKind.Utc);
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Clos, new DateTime(2024, 12, 31, 23, 0, 0, DateTimeKind.Utc), new DateTime(2025, 1, 2, 0, 0, 0, DateTimeKind.Utc), 30),
            Ticket(2, TicketStatus.Nouveau, new DateTime(2025, 1, 4, 0, 0, 0, DateTimeKind.Utc)));
        await db.SaveChangesAsync();

        var response = await new AnalyticsService(db).GetDashboardAsync(new AnalyticsDashboardRequest
        {
            From = from,
            To = to,
            Granularity = "month",
            Timezone = "UTC"
        });

        var period = Assert.Single(response.Flow);
        Assert.Equal(1, period.CreatedCount);
        Assert.Equal(1, period.ClosedCount);
        Assert.Equal(0, period.NetFlow);
        Assert.Equal(1, period.ClosureRate);
    }

    [Fact]
    public async Task Flow_DefaultTunisMonthGroupsUtcBoundaryEventIntoJanuary()
    {
        await using var db = CreateContext();
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Nouveau, Utc(2024, 12, 31, 23)),
            Ticket(2, TicketStatus.Nouveau, Utc(2025, 1, 4)));
        await db.SaveChangesAsync();

        var service = new AnalyticsService(db);
        var response = await service.GetDashboardAsync(new AnalyticsDashboardRequest
        {
        From = new DateTime(2025, 1, 1),
        To = new DateTime(2025, 1, 31),
        Granularity = "month"
        });

        var period = Assert.Single(response.Flow);
        Assert.Equal("2025-01", period.Period);
        Assert.Equal(2, period.CreatedCount);

        var utcResponse = await service.GetDashboardAsync(new AnalyticsDashboardRequest
        {
            From = new DateTime(2024, 12, 1),
            To = new DateTime(2024, 12, 31),
            Granularity = "month",
            Timezone = "UTC"
        });

        var utcPeriod = Assert.Single(utcResponse.Flow);
        Assert.Equal("2024-12", utcPeriod.Period);
        Assert.Equal(1, utcPeriod.CreatedCount);
    }

    [Fact]
    public async Task ResolutionTrend_DefaultTunisMonthGroupsUtcBoundaryClosureIntoJanuary()
    {
        await using var db = CreateContext();
        var referenceTime = Utc(2025, 2, 15, 12);
        db.Tickets.Add(Ticket(
            1,
            TicketStatus.Clos,
            Utc(2024, 12, 31, 22),
            Utc(2024, 12, 31, 23),
            60));
        await db.SaveChangesAsync();

        var service = new AnalyticsService(db, timeProvider: new FixedTimeProvider(referenceTime));
        var response = await service.GetDashboardAsync(new AnalyticsDashboardRequest
            {
                From = new DateTime(2025, 1, 1),
                To = new DateTime(2025, 1, 31),
                Granularity = "month"
            });

        var period = Assert.Single(response.Resolution);
        Assert.Equal("2025-01", period.Period);
        Assert.Equal(1, period.ClosedCount);

        var utcResponse = await service.GetDashboardAsync(new AnalyticsDashboardRequest
        {
            From = new DateTime(2024, 12, 1),
            To = new DateTime(2024, 12, 31),
            Granularity = "month",
            Timezone = "UTC"
        });

        var utcPeriod = Assert.Single(utcResponse.Resolution);
        Assert.Equal("2024-12", utcPeriod.Period);
        Assert.Equal(1, utcPeriod.ClosedCount);
    }

    [Fact]
    public async Task ResolutionTrend_FiltersByClosureDateNotCreationDate()
    {
        await using var db = CreateContext();
        var referenceTime = Utc(2026, 4, 10, 12);
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Clos, Utc(2026, 2, 20), Utc(2026, 3, 15), 60),
            Ticket(2, TicketStatus.Clos, Utc(2026, 3, 15), Utc(2026, 4, 2), 60));
        await db.SaveChangesAsync();

        var response = await new AnalyticsService(
                db,
                timeProvider: new FixedTimeProvider(referenceTime))
            .GetDashboardAsync(new AnalyticsDashboardRequest
            {
                From = Utc(2026, 3, 1),
                To = Utc(2026, 3, 31),
                Granularity = "month",
                Timezone = "UTC"
            });

        var period = Assert.Single(response.Resolution);
        Assert.Equal("2026-03", period.Period);
        Assert.Equal(1, period.ClosedCount);
        Assert.Equal(33120, period.MedianMinutes);
    }

    [Fact]
    public async Task ResolutionTrend_UsesCalendarDuration_NotStoredDuration()
    {
        await using var db = CreateContext();
        var created = DateTime.UtcNow.AddDays(-10);
        var closed = created.AddHours(2);
        db.Tickets.Add(Ticket(1, TicketStatus.Clos, created, closed, 1440));
        await db.SaveChangesAsync();

        var response = await new AnalyticsService(db).GetDashboardAsync(new AnalyticsDashboardRequest());

        var period = Assert.Single(response.Resolution);
        Assert.Equal(120, period.MedianMinutes);
        Assert.Equal(120, period.MeanMinutes);
    }

    [Fact]
    public async Task InvalidTopN_IsRejected()
    {
        await using var db = CreateContext();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            new AnalyticsService(db).GetDashboardAsync(new AnalyticsDashboardRequest { TopN = 0 }));
    }

    [Fact]
    public async Task Flow_WithOnlyClosedEvents_ReturnsNullRateAndWarning()
    {
        await using var db = CreateContext();
        db.Tickets.Add(Ticket(
            1,
            TicketStatus.Clos,
            new DateTime(2024, 12, 31, 23, 0, 0, DateTimeKind.Utc),
            new DateTime(2025, 1, 2, 0, 0, 0, DateTimeKind.Utc),
            30));
        await db.SaveChangesAsync();

        var response = await new AnalyticsService(db).GetDashboardAsync(new AnalyticsDashboardRequest
        {
            From = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            To = new DateTime(2025, 1, 31, 23, 59, 59, DateTimeKind.Utc),
            Granularity = "month",
            Timezone = "UTC"
        });

        var period = Assert.Single(response.Flow);
        Assert.Null(period.ClosureRate);
        Assert.Contains(response.DataQualityWarnings, warning => warning.Code == "ZERO_CLOSURE_RATE_DENOMINATOR");
    }

    [Fact]
    public async Task CategoryPriority_AppliesSnapshotFilters()
    {
        await using var db = CreateContext();
        var first = Ticket(1, TicketStatus.Ouvert, DateTime.UtcNow.AddDays(-1));
        var second = Ticket(2, TicketStatus.Ouvert, DateTime.UtcNow.AddDays(-1));
        second.Priorite = TicketPriority.Critical;
        db.Tickets.AddRange(first, second);
        await db.SaveChangesAsync();

        var response = await new AnalyticsService(db).GetDashboardAsync(new AnalyticsDashboardRequest
        {
            Priority = new[] { TicketPriority.Critical }
        });

        var cell = Assert.Single(response.CategoryPriority.Cells, x =>
            x.Category == nameof(TicketCategory.HelpDeskSupport) &&
            x.Priority == nameof(TicketPriority.Critical));
        Assert.Equal(1, cell.Count);
    }

    [Fact]
    public async Task UnsupportedGranularityAndTimezone_AreRejected()
    {
        await using var db = CreateContext();
        var service = new AnalyticsService(db);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.GetDashboardAsync(new AnalyticsDashboardRequest { Granularity = "day" }));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.GetDashboardAsync(new AnalyticsDashboardRequest { Timezone = "Europe/Paris" }));
    }

    [Fact]
    public async Task WeeklyGranularityUsesIsoWeekYearAcrossCalendarYearBoundary()
    {
        await using var db = CreateContext();
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Nouveau, Utc(2024, 12, 30)),
            Ticket(2, TicketStatus.Nouveau, Utc(2025, 1, 1)),
            Ticket(3, TicketStatus.Nouveau, Utc(2025, 1, 6)));
        await db.SaveChangesAsync();

        var response = await new AnalyticsService(db).GetDashboardAsync(new AnalyticsDashboardRequest
        {
            From = Utc(2024, 12, 29),
            To = Utc(2025, 1, 8),
            Granularity = "week"
        });

        Assert.Collection(response.Flow,
            weekOne =>
            {
                Assert.Equal("2025-W01", weekOne.Period);
                Assert.Equal(2, weekOne.CreatedCount);
            },
            weekTwo =>
            {
                Assert.Equal("2025-W02", weekTwo.Period);
                Assert.Equal(1, weekTwo.CreatedCount);
            });
    }

    [Fact]
    public async Task InvalidClosureDatesAreExcludedAndReported()
    {
        await using var db = CreateContext();
        var created = new DateTime(2025, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        db.Tickets.Add(Ticket(1, TicketStatus.Clos, created, created.AddHours(-1), 10));
        await db.SaveChangesAsync();

        var response = await new AnalyticsService(db).GetDashboardAsync(new AnalyticsDashboardRequest
        {
            From = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            To = new DateTime(2025, 1, 31, 23, 59, 59, DateTimeKind.Utc),
            Granularity = "month"
        });

        var period = Assert.Single(response.Flow);
        Assert.Equal(1, period.CreatedCount);
        Assert.Equal(0, period.ClosedCount);
        Assert.Empty(response.Resolution);
        Assert.Contains(response.DataQualityWarnings, warning => warning.Code == "INVALID_CLOSURE_EVENT");
        Assert.Contains(response.DataQualityWarnings, warning => warning.Code == "INVALID_RESOLUTION_ROW");
    }

    [Fact]
    public async Task InvalidEnumRowsAreExcludedFromDistributionAndReported()
    {
        await using var db = CreateContext();
        var ticket = Ticket(1, TicketStatus.Nouveau, DateTime.UtcNow.AddDays(-1));
        ticket.Priorite = (TicketPriority)999;
        db.Tickets.Add(ticket);
        await db.SaveChangesAsync();

        var response = await new AnalyticsService(db).GetDashboardAsync(new AnalyticsDashboardRequest());

        Assert.All(response.Distribution.Items, item => Assert.Equal(0, item.Count));
        Assert.Contains(response.DataQualityWarnings, warning =>
            warning.Code == "INVALID_ENUM_VALUE" && warning.Metric == "CH-03" && warning.Count == 1);
    }

    [Fact]
    public async Task SnapshotFiltersDoNotChangeEventBasedFlow()
    {
        await using var db = CreateContext();
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Nouveau, new DateTime(2025, 1, 5, 0, 0, 0, DateTimeKind.Utc)),
            Ticket(2, TicketStatus.Clos, new DateTime(2025, 1, 2, 0, 0, 0, DateTimeKind.Utc),
                new DateTime(2025, 1, 6, 0, 0, 0, DateTimeKind.Utc), 10));
        await db.SaveChangesAsync();

        var response = await new AnalyticsService(db).GetDashboardAsync(new AnalyticsDashboardRequest
        {
            From = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            To = new DateTime(2025, 1, 31, 23, 59, 59, DateTimeKind.Utc),
            Granularity = "month"
        });

        var period = Assert.Single(response.Flow);
        Assert.Equal(2, period.CreatedCount);
        Assert.Equal(1, period.ClosedCount);
    }

    [Fact]
    public async Task AgentFilterAppliesToDistributionAndCategoryPriority()
    {
        await using var db = CreateContext();
        var included = Ticket(1, TicketStatus.Ouvert, DateTime.UtcNow.AddDays(-1));
        var excluded = Ticket(2, TicketStatus.Ouvert, DateTime.UtcNow.AddDays(-1));
        excluded.AgentPrincipalId = 2;
        db.Tickets.AddRange(included, excluded);
        await db.SaveChangesAsync();

        var response = await new AnalyticsService(db).GetDashboardAsync(new AnalyticsDashboardRequest
        {
            AgentId = 1
        });

        Assert.Equal(1, response.Distribution.Items.Single(item =>
            item.Label == nameof(TicketStatus.Ouvert)).Count);
        Assert.Equal(1, response.CategoryPriority.Cells.Single(cell =>
            cell.Category == nameof(TicketCategory.HelpDeskSupport) &&
            cell.Priority == nameof(TicketPriority.Medium)).Count);
    }

    [Fact]
    public async Task Dashboard_InvalidatesCachedResponseAfterApplicationTicketWrite()
    {
        await using var db = CreateContext();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var ticket = Ticket(1, TicketStatus.Ouvert, DateTime.UtcNow.AddDays(-1));
        db.Tickets.Add(ticket);
        await db.SaveChangesAsync();

        var service = new AnalyticsService(db, cache: cache);
        var beforeUpdate = await service.GetDashboardAsync(new AnalyticsDashboardRequest());
        Assert.Equal(1, beforeUpdate.Kpis.Active);

        ticket.Statut = TicketStatus.Clos;
        ticket.DateFermeture = DateTime.UtcNow;
        await db.SaveChangesAsync();

        var afterUpdate = await service.GetDashboardAsync(new AnalyticsDashboardRequest());

        Assert.Equal(0, afterUpdate.Kpis.Active);
        Assert.NotSame(beforeUpdate, afterUpdate);
    }

    [Fact]
    public async Task Dashboard_ExpiresCachedResponseAfterExternalDatabaseUpdate()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var reader = new AppDbContext(options);
        await using var externalWriter = new AppDbContext(options);
        var ticket = Ticket(1, TicketStatus.Ouvert, DateTime.UtcNow.AddDays(-1));
        externalWriter.Tickets.Add(ticket);
        await externalWriter.SaveChangesAsync();

        var clock = new TestSystemClock();
        using var cache = new MemoryCache(new MemoryCacheOptions { Clock = clock });
        var service = new AnalyticsService(reader, cache: cache);
        var beforeUpdate = await service.GetDashboardAsync(new AnalyticsDashboardRequest());

        var storedTicket = await externalWriter.Tickets.SingleAsync();
        storedTicket.Statut = TicketStatus.Clos;
        storedTicket.DateFermeture = DateTime.UtcNow;
        await externalWriter.SaveChangesAsync();

        var beforeExpiry = await service.GetDashboardAsync(new AnalyticsDashboardRequest());
        Assert.Same(beforeUpdate, beforeExpiry);

        clock.UtcNow = clock.UtcNow.AddSeconds(9);
        var stillCached = await service.GetDashboardAsync(new AnalyticsDashboardRequest());
        Assert.Same(beforeUpdate, stillCached);

        clock.UtcNow = clock.UtcNow.AddSeconds(2);
        var afterExpiry = await service.GetDashboardAsync(new AnalyticsDashboardRequest());

        Assert.NotSame(beforeUpdate, afterExpiry);
        Assert.Equal(0, afterExpiry.Kpis.Active);
    }

    [Fact]
    public async Task ClientTopNAndOthersReconcileToEligiblePopulation()
    {
        await using var db = CreateContext();
        var first = Ticket(1, TicketStatus.Ouvert, DateTime.UtcNow.AddDays(-1));
        var second = Ticket(2, TicketStatus.Ouvert, DateTime.UtcNow.AddDays(-1));
        second.ClientId = 2;
        db.Companies.AddRange(
            new Companies { Id = 1, RaisonSociale = "Client 1" },
            new Companies { Id = 2, RaisonSociale = "Client 2" });
        db.Tickets.AddRange(first, second);
        await db.SaveChangesAsync();

        var response = await new AnalyticsService(db).GetDashboardAsync(new AnalyticsDashboardRequest
        {
            TopN = 1,
            IncludeOthers = true
        });

        Assert.Single(response.Clients.Items);
        Assert.Equal(1, response.Clients.OthersCount);
        Assert.Equal(response.Clients.TotalEligible, response.Clients.Items.Sum(item => item.Count) + response.Clients.OthersCount);
    }

    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static Ticket Ticket(
        int id,
        TicketStatus status,
        DateTime creation,
        DateTime? closure = null,
        double? duration = null)
    {
        return new Ticket
        {
            Id = id,
            Titre = $"Ticket {id}",
            Description = "Analytics test",
            CategorieId = (int)TicketCategory.HelpDeskSupport,
            Statut = status,
            Priorite = TicketPriority.Medium,
            DateCreation = creation,
            DateFermeture = closure,
            DureeReelleMinutes = duration,
            ClientId = 1,
            AgentPrincipalId = 1
        };
    }

    private static void AssertNoCurrentPopulation(
        AnalyticsDashboardResponse response,
        int expectedFutureScheduled)
    {
        Assert.Equal(0, response.Kpis.Total);
        Assert.Equal(0, response.Kpis.Active);
        Assert.Equal(0, response.Kpis.Closed);
        Assert.Equal(expectedFutureScheduled, response.Kpis.FutureScheduled);
        Assert.Null(response.Kpis.ClosureRate);
        Assert.Null(response.Kpis.ResolutionMedianMinutes);
        Assert.Null(response.Kpis.AgingMedianDays);
        Assert.Empty(response.Flow);
        Assert.Empty(response.Workload.Agents);
        Assert.Equal(0, response.Clients.TotalEligible);
        Assert.All(
            response.Distributions.Values.SelectMany(section => section.Items),
            item =>
            {
                Assert.Equal(0, item.Count);
                Assert.Equal(0d, item.Percentage);
            });
        Assert.All(response.CategoryPriority.Cells, cell =>
        {
            Assert.Equal(0, cell.Count);
            Assert.Equal(0d, cell.Share);
        });
    }

    private static DateTime Utc(int year, int month, int day, int hour = 0)
        => new(year, month, day, hour, 0, 0, DateTimeKind.Utc);

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _referenceTime;

        public int GetUtcNowCallCount { get; private set; }

        public FixedTimeProvider(DateTime referenceTimeUtc)
        {
            _referenceTime = new DateTimeOffset(
                DateTime.SpecifyKind(referenceTimeUtc, DateTimeKind.Utc));
        }

        public override DateTimeOffset GetUtcNow()
        {
            GetUtcNowCallCount++;
            return _referenceTime;
        }
    }

    private sealed class TestSystemClock : ISystemClock
    {
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UtcNow;
    }
}
