using Microsoft.EntityFrameworkCore;
using SmartTickets.Core.DTOs.Report;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.Services;

namespace SmartTickets.Tests.Report;

public sealed class ReportDataLayerTests
{
    [Fact]
    public void ReportPeriod_DefaultUsesThreeCompletedAfricaTunisMonths()
    {
        var reference = new DateTime(2026, 11, 21, 12, 0, 0, DateTimeKind.Utc);

        var period = ReportPeriodHelper.Resolve(null, null, "Africa/Tunis", reference);

        Assert.Equal(new DateTime(2026, 7, 31, 23, 0, 0, DateTimeKind.Utc), period.From);
        Assert.Equal(new DateTime(2026, 10, 31, 23, 0, 0, DateTimeKind.Utc), period.To);
        Assert.Equal("Africa/Tunis", period.TimeZone);
    }

    [Fact]
    public void ReportPeriod_ExplicitEndIsExclusiveAndConvertedFromAfricaTunis()
    {
        var period = ReportPeriodHelper.Resolve(
            new DateTime(2026, 8, 1),
            new DateTime(2026, 10, 31),
            "Africa/Tunis",
            new DateTime(2026, 11, 21, 12, 0, 0, DateTimeKind.Utc));

        Assert.Equal(new DateTime(2026, 7, 31, 23, 0, 0, DateTimeKind.Utc), period.From);
        Assert.Equal(new DateTime(2026, 10, 31, 23, 0, 0, DateTimeKind.Utc), period.To);
    }

    [Fact]
    public async Task Report_FromOnlyWithoutTimeZoneUsesTunisForMetadataAndInclusiveQueryBoundary()
    {
        await using var db = CreateContext();
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Client",
            MaxHeuresTraitementTicket = 24m
        });
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Ouvert, new DateTime(2026, 1, 31, 22, 59, 59, DateTimeKind.Utc), TicketPriority.High),
            Ticket(2, TicketStatus.Ouvert, new DateTime(2026, 1, 31, 23, 0, 0, DateTimeKind.Utc), TicketPriority.High));
        await db.SaveChangesAsync();

        var report = await new ReportService(new ReportDataQueryService(db)).GetReportAsync(
            new ReportRequestDto { From = new DateTime(2026, 2, 1) });

        Assert.Equal("Africa/Tunis", report.Metadata.TimeZone);
        Assert.Equal(new DateTime(2026, 1, 31, 23, 0, 0, DateTimeKind.Utc), report.Metadata.From);
        Assert.Null(report.Metadata.To);
        Assert.Equal(1, report.Kpis.TotalTickets);
    }

    [Fact]
    public async Task Report_GroupsClosureTrendsByReportTimezone()
    {
        await using var db = CreateContext();
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Client",
            MaxHeuresTraitementTicket = 2m
        });
        var ticket = Ticket(
            1,
            TicketStatus.Clos,
            new DateTime(2026, 10, 31, 22, 30, 0, DateTimeKind.Utc),
            TicketPriority.High,
            60);
        ticket.DateFermeture = new DateTime(2026, 10, 31, 23, 30, 0, DateTimeKind.Utc);
        db.Tickets.Add(ticket);
        await db.SaveChangesAsync();

        var report = await new ReportService(new ReportDataQueryService(db)).GetReportAsync(
            new ReportRequestDto
            {
                From = new DateTime(2026, 10, 1),
                To = new DateTime(2026, 11, 30),
                TimeZone = "Africa/Tunis"
            });

        Assert.Equal("2026-11", Assert.Single(report.Performance.ResolutionTrends).Period);
        Assert.Equal("2026-11", Assert.Single(report.Sla.HistoricalTrends).Period);
        Assert.Equal(new DateTime(2026, 9, 30, 23, 0, 0, DateTimeKind.Utc), report.Metadata.From);
        Assert.Equal(new DateTime(2026, 11, 30, 23, 0, 0, DateTimeKind.Utc), report.Metadata.To);
        Assert.Equal(1, report.Kpis.TotalTickets);
    }

    [Fact]
    public async Task CohortClosure_UsesCreatedCohortAndExcludesFutureAndLateClosure()
    {
        await using var db = CreateContext();
        var reference = new DateTime(2026, 11, 21, 12, 0, 0, DateTimeKind.Utc);
        var from = new DateTime(2026, 8, 1, 0, 0, 0, DateTimeKind.Utc);
        var to = new DateTime(2026, 10, 31, 0, 0, 0, DateTimeKind.Utc);

        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Clos, new DateTime(2026, 8, 5, 0, 0, 0, DateTimeKind.Utc), TicketPriority.High, 60),
            Ticket(2, TicketStatus.Clos, new DateTime(2026, 9, 5, 0, 0, 0, DateTimeKind.Utc), TicketPriority.High, 60),
            Ticket(3, TicketStatus.Ouvert, new DateTime(2026, 10, 5, 0, 0, 0, DateTimeKind.Utc), TicketPriority.High),
            Ticket(4, TicketStatus.Clos, new DateTime(2026, 12, 5, 0, 0, 0, DateTimeKind.Utc), TicketPriority.High, 60),
            Ticket(5, TicketStatus.Nouveau, new DateTime(2026, 12, 5, 0, 0, 0, DateTimeKind.Utc), TicketPriority.High));
        await db.SaveChangesAsync();

        var ticket1 = await db.Tickets.FindAsync(1);
        ticket1!.DateFermeture = new DateTime(2026, 9, 5, 0, 0, 0, DateTimeKind.Utc);
        var ticket2 = await db.Tickets.FindAsync(2);
        ticket2!.DateFermeture = new DateTime(2026, 11, 2, 0, 0, 0, DateTimeKind.Utc);
        var ticket4 = await db.Tickets.FindAsync(4);
        ticket4!.DateFermeture = new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc);
        await db.SaveChangesAsync();

        var context = await new ReportDataQueryService(db).GetSnapshotAsync(
            new ReportRequestDto
            {
                From = from,
                To = to,
                TimeZone = "UTC"
            },
            reference);

        Assert.Equal(3, context.CohortClosureEligibleCount);
        Assert.Equal(1, context.CohortClosedCount);
    }

    [Fact]
    public async Task Report_DefaultThreeCompletedMonthsHasPreviousThreeMonthsComparison()
    {
        await using var db = CreateContext();
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Ouvert, new DateTime(2026, 8, 1), TicketPriority.High),
            Ticket(2, TicketStatus.Ouvert, new DateTime(2026, 9, 1), TicketPriority.High),
            Ticket(3, TicketStatus.Ouvert, new DateTime(2026, 5, 1), TicketPriority.High));
        await db.SaveChangesAsync();

        var fixedTimeProvider = new ManualTimeProvider(
            new DateTimeOffset(2026, 11, 15, 12, 0, 0, TimeSpan.Zero));
        var reportService = new ReportService(
            new ReportDataQueryService(db),
            new ReportKpiService(),
            null,
            null,
            null,
            null,
            timeProvider: fixedTimeProvider);
        var response = await reportService.GetReportAsync(
            new ReportRequestDto
            {
                TimeZone = "Africa/Tunis"
            });

        Assert.Equal(new DateTime(2026, 7, 31, 23, 0, 0, DateTimeKind.Utc), response.Metadata.From);
        Assert.Equal(new DateTime(2026, 10, 31, 23, 0, 0, DateTimeKind.Utc), response.Metadata.To);
        Assert.Equal("Africa/Tunis", response.Metadata.TimeZone);
        Assert.Equal(2d, FindKpi(response, "TotalTickets").Value);
        Assert.Equal(1d, FindKpi(response, "TotalTickets").PreviousValue);
    }

    [Fact]
    public async Task Report_FromOnlyIncludesAllTicketsAfterTheTunisStartBoundary()
    {
        await using var db = CreateContext();
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Ouvert, new DateTime(2026, 1, 31, 22, 59, 59, DateTimeKind.Utc), TicketPriority.High),
            Ticket(2, TicketStatus.Ouvert, new DateTime(2026, 1, 31, 23, 0, 0, DateTimeKind.Utc), TicketPriority.High),
            Ticket(3, TicketStatus.Ouvert, new DateTime(2026, 2, 2, 12, 0, 0, DateTimeKind.Utc), TicketPriority.High),
            Ticket(4, TicketStatus.Ouvert, new DateTime(2026, 2, 3, 0, 1, 0, DateTimeKind.Utc), TicketPriority.High));
        await db.SaveChangesAsync();

        var reference = new DateTime(2026, 2, 3, 0, 0, 0, DateTimeKind.Utc);
        var service = new ReportService(
            new ReportDataQueryService(db),
            new ReportKpiService(),
            null,
            null,
            null,
            null,
            timeProvider: new ManualTimeProvider(new DateTimeOffset(reference)));
        var report = await service.GetReportAsync(new ReportRequestDto
        {
            From = new DateTime(2026, 2, 1),
            TimeZone = "Africa/Tunis"
        });

        Assert.Equal(new DateTime(2026, 1, 31, 23, 0, 0, DateTimeKind.Utc), report.Metadata.From);
        Assert.Null(report.Metadata.To);
        Assert.Equal(2, report.Kpis.TotalTickets);
        Assert.Null(FindKpi(report, "TotalTickets").PreviousValue);
    }

    [Fact]
    public async Task Report_ToOnlyIncludesAllHistoryThroughTheTunisEndBoundary()
    {
        await using var db = CreateContext();
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Ouvert, new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc), TicketPriority.High),
            Ticket(2, TicketStatus.Ouvert, new DateTime(2026, 1, 31, 22, 59, 59, DateTimeKind.Utc), TicketPriority.High),
            Ticket(3, TicketStatus.Ouvert, new DateTime(2026, 1, 31, 23, 0, 0, DateTimeKind.Utc), TicketPriority.High));
        await db.SaveChangesAsync();

        var reference = new DateTime(2026, 2, 15, 12, 0, 0, DateTimeKind.Utc);
        var service = new ReportService(
            new ReportDataQueryService(db),
            new ReportKpiService(),
            null,
            null,
            null,
            null,
            timeProvider: new ManualTimeProvider(new DateTimeOffset(reference)));
        var report = await service.GetReportAsync(new ReportRequestDto
        {
            To = new DateTime(2026, 1, 31),
            TimeZone = "Africa/Tunis"
        });

        Assert.Null(report.Metadata.From);
        Assert.Equal(new DateTime(2026, 1, 31, 23, 0, 0, DateTimeKind.Utc), report.Metadata.To);
        Assert.Equal(2, report.Kpis.TotalTickets);
        Assert.Null(FindKpi(report, "TotalTickets").PreviousValue);
    }

    [Fact]
    public async Task Snapshot_AppliesPeriodAndFilters()
    {
        await using var db = CreateContext();
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Ouvert, new DateTime(2026, 1, 2), TicketPriority.High),
            Ticket(2, TicketStatus.Clos, new DateTime(2026, 1, 3), TicketPriority.Critical),
            Ticket(3, TicketStatus.Ouvert, new DateTime(2026, 2, 1), TicketPriority.High));
        await db.SaveChangesAsync();

        var context = await new ReportDataQueryService(db).GetSnapshotAsync(
            new ReportRequestDto
            {
                From = new DateTime(2026, 1, 1),
                To = new DateTime(2026, 1, 31),
                Priority = new[] { TicketPriority.High }
            },
            new DateTime(2026, 2, 1));

        Assert.Equal(1, context.TotalTickets);
        Assert.Equal(0, context.ClosedTickets);
        Assert.Equal(1, context.ActiveTickets);
    }

    [Fact]
    public async Task Snapshot_ToDateIncludesTheEntireBusinessDay()
    {
        await using var db = CreateContext();
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Ouvert, new DateTime(2026, 1, 31, 0, 1, 0), TicketPriority.High),
            Ticket(2, TicketStatus.Ouvert, new DateTime(2026, 1, 31, 12, 0, 0), TicketPriority.High),
            Ticket(3, TicketStatus.Ouvert, new DateTime(2026, 1, 31, 23, 59, 0), TicketPriority.High),
            Ticket(4, TicketStatus.Ouvert, new DateTime(2026, 2, 1, 0, 0, 0), TicketPriority.High));
        await db.SaveChangesAsync();

        var context = await new ReportDataQueryService(db).GetSnapshotAsync(
            new ReportRequestDto { To = new DateTime(2026, 1, 31), TimeZone = "UTC" },
            new DateTime(2026, 2, 1));

        Assert.Equal(3, context.TotalTickets);
    }

    [Fact]
    public async Task Snapshot_SameDayPeriodIncludesTheEntireDay()
    {
        await using var db = CreateContext();
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Ouvert, new DateTime(2026, 1, 31, 0, 0, 0), TicketPriority.High),
            Ticket(2, TicketStatus.Ouvert, new DateTime(2026, 1, 31, 23, 59, 59), TicketPriority.High),
            Ticket(3, TicketStatus.Ouvert, new DateTime(2026, 2, 1, 0, 0, 0), TicketPriority.High));
        await db.SaveChangesAsync();

        var context = await new ReportDataQueryService(db).GetSnapshotAsync(
            new ReportRequestDto
            {
                From = new DateTime(2026, 1, 31),
                To = new DateTime(2026, 1, 31),
                TimeZone = "UTC"
            },
            new DateTime(2026, 2, 1));

        Assert.Equal(2, context.TotalTickets);
    }

    [Fact]
    public async Task Report_RepresentsEmptyPopulationWithoutInvalidRates()
    {
        await using var db = CreateContext();
        var response = await new ReportService(new ReportDataQueryService(db)).GetReportAsync(
            new ReportRequestDto { From = new DateTime(2026, 1, 1), To = new DateTime(2026, 1, 31) });

        Assert.Equal(0, response.Kpis.TotalTickets);
        Assert.Null(response.Kpis.ClosureRate);
        Assert.Contains(response.DataQuality, item => item.Code == "EMPTY_REPORT_POPULATION");
        Assert.Null(response.Resolution.AverageMinutes);
        Assert.Null(response.Resolution.MedianMinutes);
        Assert.Null(response.Satisfaction.Real.Average);
        Assert.Empty(response.Workload.Agents);
    }

    [Fact]
    public async Task Report_ComputesVolumeClosureAndClosureRate()
    {
        await using var db = CreateContext();
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Clos, new DateTime(2026, 1, 2), TicketPriority.High),
            Ticket(2, TicketStatus.Clos, new DateTime(2026, 1, 3), TicketPriority.High),
            Ticket(3, TicketStatus.Clos, new DateTime(2026, 1, 4), TicketPriority.High),
            Ticket(4, TicketStatus.Ouvert, new DateTime(2026, 1, 5), TicketPriority.High));
        await db.SaveChangesAsync();

        var response = await Report(db, new DateTime(2026, 1, 1), new DateTime(2026, 1, 31));

        Assert.Equal(4, response.Kpis.TotalTickets);
        Assert.Equal(3, response.Kpis.ClosedTickets);
        Assert.Equal(1, response.Kpis.ActiveTickets);
        Assert.Equal(75d, response.Kpis.ClosureRate);
    }

    [Fact]
    public async Task Report_FiguresAndNarrativeChangeWithTheSourcePopulation()
    {
        await using var lowVolumeDb = CreateContext();
        lowVolumeDb.Tickets.Add(
            Ticket(1, TicketStatus.Ouvert, new DateTime(2026, 1, 2), TicketPriority.High));
        await lowVolumeDb.SaveChangesAsync();

        await using var highVolumeDb = CreateContext();
        highVolumeDb.Tickets.AddRange(
            Ticket(1, TicketStatus.Clos, new DateTime(2026, 1, 2), TicketPriority.High, 60),
            Ticket(2, TicketStatus.Clos, new DateTime(2026, 1, 3), TicketPriority.High, 120),
            Ticket(3, TicketStatus.Ouvert, new DateTime(2026, 1, 4), TicketPriority.High));
        await highVolumeDb.SaveChangesAsync();

        var from = new DateTime(2026, 1, 1);
        var to = new DateTime(2026, 1, 31);
        var lowVolume = await Report(lowVolumeDb, from, to);
        var highVolume = await Report(highVolumeDb, from, to);

        Assert.Equal(1, lowVolume.Kpis.TotalTickets);
        Assert.Equal(3, highVolume.Kpis.TotalTickets);
        Assert.Equal(0, lowVolume.Kpis.ClosedTickets);
        Assert.Equal(2, highVolume.Kpis.ClosedTickets);

        var lowNarrative = Assert.Single(lowVolume.NarrativeContext.NarrativeBlocks,
            block => block.SectionId == "activity" && block.TemplateId == "SECTION_ANALYSIS");
        var highNarrative = Assert.Single(highVolume.NarrativeContext.NarrativeBlocks,
            block => block.SectionId == "activity" && block.TemplateId == "SECTION_ANALYSIS");
        Assert.NotEqual(lowNarrative.RenderedText, highNarrative.RenderedText);
    }

    [Fact]
    public async Task Report_ExcludesTicketsCreatedAfterPredictiveReferenceTimeFromSnapshot()
    {
        await using var db = CreateContext();
        var now = DateTime.UtcNow;
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Ouvert, now.AddHours(-1), TicketPriority.High),
            Ticket(2, TicketStatus.Nouveau, now.AddDays(1), TicketPriority.High));
        await db.SaveChangesAsync();

        var response = await new ReportService(new ReportDataQueryService(db))
            .GetReportAsync(new ReportRequestDto
            {
                From = now.AddDays(-1),
                To = now.AddDays(2)
            });

        Assert.Equal(1, response.Kpis.TotalTickets);
        Assert.Equal(1, response.Kpis.ActiveTickets);
        Assert.Equal(1, Assert.Single(response.Workload.Agents).ActiveTickets);
        Assert.Equal(0d, response.Kpis.ClosureRate);
        var closureRate = Assert.Single(response.Kpis.Items, item => item.Key == "ClosureRate");
        Assert.Equal(0, closureRate.Numerator);
        Assert.Equal(1, closureRate.PopulationCount);
        var closureRateContext = Assert.Single(
            response.NarrativeContext.Kpis,
            item => item.KpiId == "ClosureRate");
        Assert.Equal(0, closureRateContext.Numerator);
        Assert.Equal(1, closureRateContext.PopulationCount);
        Assert.DoesNotContain("FutureScheduledTickets", System.Text.Json.JsonSerializer.Serialize(response));
    }

    [Fact]
    public async Task Report_ExcludesClosuresAfterReferenceTimeFromHistoricalMetrics()
    {
        await using var db = CreateContext();
        var reference = new DateTime(2026, 1, 15, 12, 0, 0, DateTimeKind.Utc);
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Client",
            MaxHeuresTraitementTicket = 1m
        });
        var observedClosure = Ticket(
            1,
            TicketStatus.Clos,
            new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc),
            TicketPriority.High,
            60,
            4);
        var futureClosure = Ticket(
            2,
            TicketStatus.Clos,
            new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc),
            TicketPriority.High,
            120,
            2);
        futureClosure.DateFermeture = new DateTime(2026, 1, 16, 0, 0, 0, DateTimeKind.Utc);
        db.Tickets.AddRange(observedClosure, futureClosure);
        await db.SaveChangesAsync();

        var service = new ReportService(
            new ReportDataQueryService(db),
            new ReportKpiService(),
            null,
            null,
            null,
            null,
            timeProvider: new ManualTimeProvider(new DateTimeOffset(reference)));
        var response = await service.GetReportAsync(new ReportRequestDto
        {
            From = new DateTime(2026, 1, 1),
            To = new DateTime(2026, 1, 31),
            TimeZone = "UTC"
        });

        Assert.Equal(2, response.Kpis.TotalTickets);
        Assert.Equal(1, response.Kpis.ClosedTickets);
        Assert.Equal(50d, response.Kpis.ClosureRate);
        Assert.Equal(1, response.Resolution.ClosedCount);
        Assert.Equal(1, response.Resolution.ValidDurationCount);
        Assert.Equal(60d, response.Resolution.AverageMinutes);
        Assert.Equal(1, response.Satisfaction.Real.Population);
        Assert.Equal(1, response.Satisfaction.Real.NoteCount);
        Assert.Equal(1, response.Sla.TotalEligibleTickets);
        Assert.Equal(1, Assert.Single(response.Activity.Trends).ClosedCount);
        Assert.Equal(1, Assert.Single(response.Performance.ResolutionTrends).TicketCount);
        Assert.Equal(1, Assert.Single(response.Sla.HistoricalTrends).EligibleCount);
    }

    [Fact]
    public async Task Report_ExcludesRejectedTicketsFromActiveKpisAndWorkload()
    {
        await using var db = CreateContext();
        var active = Ticket(1, TicketStatus.Ouvert, new DateTime(2026, 1, 2), TicketPriority.High);
        active.AgentPrincipalId = 7;
        var rejected = Ticket(2, TicketStatus.Rejete, new DateTime(2026, 1, 3), TicketPriority.High);
        rejected.AgentPrincipalId = 7;
        var closed = Ticket(3, TicketStatus.Clos, new DateTime(2026, 1, 4), TicketPriority.High);
        closed.AgentPrincipalId = 7;
        db.Tickets.AddRange(active, rejected, closed);
        await db.SaveChangesAsync();

        var response = await Report(db, new DateTime(2026, 1, 1), new DateTime(2026, 1, 31));

        Assert.Equal(3, response.Kpis.TotalTickets);
        Assert.Equal(1, response.Kpis.ActiveTickets);
        Assert.Equal(1, response.Kpis.ClosedTickets);
        var workload = Assert.Single(response.Workload.Agents);
        Assert.Equal(1, workload.ActiveTickets);
        Assert.Equal(1, workload.ClosedTickets);
    }

    [Fact]
    public async Task Report_ComputesAverageAndMedianResolutionFromValidClosedDurations()
    {
        await using var db = CreateContext();
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Clos, new DateTime(2026, 1, 1), TicketPriority.High, 60),
            Ticket(2, TicketStatus.Clos, new DateTime(2026, 1, 2), TicketPriority.High, 60),
            Ticket(3, TicketStatus.Clos, new DateTime(2026, 1, 3), TicketPriority.High, 120),
            Ticket(4, TicketStatus.Clos, new DateTime(2026, 1, 4), TicketPriority.High, 180),
            Ticket(5, TicketStatus.Clos, new DateTime(2026, 1, 5), TicketPriority.High, 600));
        await db.SaveChangesAsync();

        var response = await Report(db, new DateTime(2026, 1, 1), new DateTime(2026, 1, 31));

        Assert.Equal(204d, response.Resolution.AverageMinutes);
        Assert.Equal(120d, response.Resolution.MedianMinutes);
        Assert.Equal(120d, FindKpi(response, "MedianResolutionTime").Value);
    }

    [Fact]
    public async Task NarrativeContext_PreservesDerivedNatureForCalculatedReportMetrics()
    {
        await using var db = CreateContext();
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Clos, new DateTime(2026, 1, 1), TicketPriority.High, 60),
            Ticket(2, TicketStatus.Clos, new DateTime(2026, 1, 2), TicketPriority.High, 120));
        await db.SaveChangesAsync();

        var response = await Report(db, new DateTime(2026, 1, 1), new DateTime(2026, 1, 31));

        Assert.Equal("DERIVED", Assert.Single(response.NarrativeContext.Kpis, item => item.KpiId == "AverageResolutionTime").DataNature);
        Assert.Equal("DERIVED", Assert.Single(response.NarrativeContext.Kpis, item => item.KpiId == "ClosureRate").DataNature);
        Assert.Equal("DERIVED", Assert.Single(response.NarrativeContext.Kpis, item => item.KpiId == "real-satisfaction-average").DataNature);
        Assert.All(response.Performance.ResolutionTrends, item => Assert.Equal("DERIVED", item.DataNature));
        Assert.All(response.Sla.HistoricalTrends, item => Assert.Equal("DERIVED", item.DataNature));
    }

    [Fact]
    public async Task Report_ComputesResolutionPercentilesAndKeepsCappedDuration()
    {
        await using var db = CreateContext();
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Clos, new DateTime(2026, 1, 1), TicketPriority.High, 60),
            Ticket(2, TicketStatus.Clos, new DateTime(2026, 1, 2), TicketPriority.High, 120),
            Ticket(3, TicketStatus.Clos, new DateTime(2026, 1, 3), TicketPriority.High, 180),
            Ticket(4, TicketStatus.Clos, new DateTime(2026, 1, 4), TicketPriority.High, 1440));
        await db.SaveChangesAsync();

        var response = await Report(db, new DateTime(2026, 1, 1), new DateTime(2026, 1, 31));

        Assert.Equal(105d, response.Resolution.P25Minutes);
        Assert.Equal(495d, response.Resolution.P75Minutes);
        Assert.Equal(1062d, response.Resolution.P90Minutes!.Value, precision: 10);
        Assert.Equal(1062d, Assert.Single(response.NarrativeContext.Kpis, item => item.KpiId == "P90ResolutionTime").Value!.Value, precision: 10);
        Assert.Contains(response.DataQuality, item => item.Code == "CAPPED_RESOLUTION_DURATION");
    }

    [Fact]
    public async Task Report_ExcludesInvalidResolutionDurationsAndReportsQuality()
    {
        await using var db = CreateContext();
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Clos, new DateTime(2026, 1, 1), TicketPriority.High),
            Ticket(2, TicketStatus.Clos, new DateTime(2026, 1, 2), TicketPriority.High, 0));
        await db.SaveChangesAsync();

        var response = await Report(db, new DateTime(2026, 1, 1), new DateTime(2026, 1, 31));

        Assert.Null(response.Resolution.AverageMinutes);
        Assert.Null(response.Resolution.MedianMinutes);
        Assert.Contains(response.DataQuality, item => item.Code == "NO_VALID_RESOLUTION_DURATION");
    }

    [Fact]
    public async Task Report_SatisfactionExcludesNullAndOutOfRangeNotes()
    {
        await using var db = CreateContext();
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Clos, new DateTime(2026, 1, 2), TicketPriority.High, note: 1),
            Ticket(2, TicketStatus.Clos, new DateTime(2026, 1, 3), TicketPriority.High, note: 5),
            Ticket(3, TicketStatus.Clos, new DateTime(2026, 1, 4), TicketPriority.High, note: 0),
            Ticket(4, TicketStatus.Clos, new DateTime(2026, 1, 5), TicketPriority.High, note: 6),
            Ticket(5, TicketStatus.Clos, new DateTime(2026, 1, 6), TicketPriority.High, note: null));
        await db.SaveChangesAsync();

        var response = await Report(db, new DateTime(2026, 1, 1), new DateTime(2026, 1, 31));

        Assert.Equal(5, response.Satisfaction.Real.Population);
        Assert.Equal(2, response.Satisfaction.Real.NoteCount);
        Assert.Equal(3d, response.Satisfaction.Real.Average);
        Assert.Equal(3d, response.Satisfaction.Real.Median);
        Assert.Equal(40d, response.Satisfaction.Real.Coverage);
        Assert.Equal(new[] { 1, 5 }, response.Satisfaction.Real.Distribution.Select(item => item.Note));
    }

    [Fact]
    public async Task Report_UsesRecordedNotesFromClosedTicketsForHistoricalSatisfaction()
    {
        await using var db = CreateContext();
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Ouvert, new DateTime(2026, 1, 1), TicketPriority.High, note: 1),
            Ticket(2, TicketStatus.Clos, new DateTime(2026, 1, 2), TicketPriority.High, note: 2),
            Ticket(3, TicketStatus.Clos, new DateTime(2026, 1, 3), TicketPriority.High, note: 3),
            Ticket(4, TicketStatus.Clos, new DateTime(2026, 1, 4), TicketPriority.High, note: 4),
            Ticket(5, TicketStatus.Clos, new DateTime(2026, 1, 5), TicketPriority.High, note: 5),
            Ticket(6, TicketStatus.Clos, new DateTime(2026, 1, 6), TicketPriority.High));
        await db.SaveChangesAsync();

        var response = await Report(db, new DateTime(2026, 1, 1), new DateTime(2026, 1, 31));

        Assert.Equal(5, response.Satisfaction.Real.Population);
        Assert.Equal(4, response.Satisfaction.Real.NoteCount);
        Assert.Equal(3.5d, response.Satisfaction.Real.Average);
        Assert.Equal(3.5d, response.Satisfaction.Real.Median);
        Assert.Equal(new[] { 2, 3, 4, 5 }, response.Satisfaction.Real.Distribution.Select(item => item.Note));
        Assert.All(response.Satisfaction.Real.Distribution, item => Assert.Equal(1, item.Count));
        Assert.Equal(100d, response.Satisfaction.Real.Distribution.Sum(item => item.Share));
        Assert.Null(response.Satisfaction.Predicted.Average);
        Assert.Equal(4d, FindKpi(response, "RatedTickets").Value);
        Assert.Equal("PARTIAL", FindKpi(response, "AverageRealCustomerSatisfaction").DataQualityStatus);
        Assert.DoesNotContain(response.DataQuality, item => item.Code == "UNVERIFIED_NOTE_PROVENANCE");
    }

    [Fact]
    public async Task Report_ComputesHistoricalSlaUsingStrictConfiguredThreshold()
    {
        await using var db = CreateContext();
        db.Companies.Add(new Companies { Id = 1, RaisonSociale = "Client", MaxHeuresTraitementTicket = 1m });
        var compliant = Ticket(1, TicketStatus.Clos, new DateTime(2026, 1, 1), TicketPriority.High, 60);
        compliant.DateFermeture = compliant.DateCreation.AddHours(1);
        var breached = Ticket(2, TicketStatus.Clos, new DateTime(2026, 1, 2), TicketPriority.High, 120);
        breached.DateFermeture = breached.DateCreation.AddHours(2);
        db.Tickets.AddRange(compliant, breached);
        await db.SaveChangesAsync();

        var response = await Report(db, new DateTime(2026, 1, 1), new DateTime(2026, 1, 31));

        Assert.Equal(1, response.Sla.CompliantCount);
        Assert.Equal(1, response.Sla.BreachedCount);
        Assert.Equal(2, response.Sla.TotalEligibleTickets);
        Assert.Equal(50d, response.Sla.ComplianceRate);
    }

    [Fact]
    public async Task Report_PreservesStrictSlaPrecisionAtExactAndFractionalBoundaries()
    {
        await using var db = CreateContext();
        db.Companies.AddRange(
            new Companies { Id = 1, RaisonSociale = "Whole", MaxHeuresTraitementTicket = 1m },
            new Companies { Id = 2, RaisonSociale = "Fractional", MaxHeuresTraitementTicket = 1.23m });

        var exact = Ticket(1, TicketStatus.Clos, new DateTime(2026, 1, 1), TicketPriority.High, 60);
        exact.DateFermeture = exact.DateCreation.AddMinutes(60);
        var above = Ticket(2, TicketStatus.Clos, new DateTime(2026, 1, 2), TicketPriority.High, 61);
        above.DateFermeture = above.DateCreation.AddMinutes(60).AddMinutes(1);
        var below = Ticket(3, TicketStatus.Clos, new DateTime(2026, 1, 3), TicketPriority.High, 59);
        below.DateFermeture = below.DateCreation.AddMinutes(59);
        var fractional = Ticket(4, TicketStatus.Clos, new DateTime(2026, 1, 4), TicketPriority.High, 74);
        fractional.ClientId = 2;
        fractional.DateFermeture = fractional.DateCreation.AddMinutes(1.23 * 60);
        var active = Ticket(5, TicketStatus.Ouvert, new DateTime(2026, 1, 5), TicketPriority.High);
        var missingClosure = Ticket(6, TicketStatus.Clos, new DateTime(2026, 1, 6), TicketPriority.High);
        missingClosure.DateFermeture = null;
        db.Tickets.AddRange(exact, above, below, fractional, active, missingClosure);
        await db.SaveChangesAsync();

        var response = await Report(db, new DateTime(2026, 1, 1), new DateTime(2026, 1, 31));

        Assert.Equal(4, response.Sla.TotalEligibleTickets);
        Assert.Equal(2, response.Sla.CompliantCount);
        Assert.Equal(2, response.Sla.BreachedCount);
    }

    [Fact]
    public async Task Report_DoesNotTreatMissingOrInvalidSlaThresholdAsZero()
    {
        await using var db = CreateContext();
        db.Companies.AddRange(
            new Companies { Id = 1, RaisonSociale = "Missing" },
            new Companies { Id = 2, RaisonSociale = "Invalid", MaxHeuresTraitementTicket = 0m },
            new Companies { Id = 3, RaisonSociale = "Negative", MaxHeuresTraitementTicket = -1m });
        var missing = Ticket(1, TicketStatus.Clos, new DateTime(2026, 1, 1), TicketPriority.High);
        missing.ClientId = 1;
        var invalid = Ticket(2, TicketStatus.Clos, new DateTime(2026, 1, 2), TicketPriority.High);
        invalid.ClientId = 2;
        var negative = Ticket(3, TicketStatus.Clos, new DateTime(2026, 1, 3), TicketPriority.High);
        negative.ClientId = 3;
        db.Tickets.AddRange(missing, invalid, negative);
        await db.SaveChangesAsync();

        var response = await Report(db, new DateTime(2026, 1, 1), new DateTime(2026, 1, 31));

        Assert.Equal(0, response.Sla.TotalEligibleTickets);
        Assert.Equal(1, response.Sla.MissingThresholdCount);
        Assert.Equal(2, response.Sla.InvalidThresholdCount);
        Assert.Null(response.Sla.ComplianceRate);
        var historicalMonth = Assert.Single(response.Sla.HistoricalTrends);
        Assert.Equal("2026-01", historicalMonth.Period);
        Assert.Equal(0, historicalMonth.EligibleCount);
        Assert.Null(historicalMonth.ComplianceRate);
        Assert.Equal("NOT_AVAILABLE", historicalMonth.Status);
    }

    [Fact]
    public async Task Report_HistoricalSlaTrendsKeepEachMonthsEligibleDenominator()
    {
        await using var db = CreateContext();
        db.Companies.AddRange(
            new Companies { Id = 1, RaisonSociale = "Configured", MaxHeuresTraitementTicket = 1m },
            new Companies { Id = 2, RaisonSociale = "Missing threshold" });
        var januaryCompliant = Ticket(1, TicketStatus.Clos, new DateTime(2026, 1, 2), TicketPriority.High, 30);
        januaryCompliant.DateFermeture = new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc);
        var januaryBreached = Ticket(2, TicketStatus.Clos, new DateTime(2026, 1, 4), TicketPriority.High, 90);
        januaryBreached.DateFermeture = new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc);
        var februaryCompliant = Ticket(3, TicketStatus.Clos, new DateTime(2026, 2, 1), TicketPriority.High, 45);
        februaryCompliant.DateFermeture = new DateTime(2026, 2, 2, 0, 0, 0, DateTimeKind.Utc);
        var februaryInvalid = Ticket(4, TicketStatus.Clos, new DateTime(2026, 2, 3), TicketPriority.High, 0);
        februaryInvalid.DateFermeture = new DateTime(2026, 2, 4, 0, 0, 0, DateTimeKind.Utc);
        var marchMissingThreshold = Ticket(5, TicketStatus.Clos, new DateTime(2026, 3, 1), TicketPriority.High, 30);
        marchMissingThreshold.ClientId = 2;
        marchMissingThreshold.DateFermeture = new DateTime(2026, 3, 2, 0, 0, 0, DateTimeKind.Utc);
        db.Tickets.AddRange(januaryCompliant, januaryBreached, februaryCompliant, februaryInvalid, marchMissingThreshold);
        await db.SaveChangesAsync();

        var response = await Report(db, new DateTime(2026, 1, 1), new DateTime(2026, 3, 31));

        var january = Assert.Single(response.Sla.HistoricalTrends, item => item.Period == "2026-01");
        Assert.Equal(2, january.EligibleCount);
        Assert.Equal(1, january.CompliantCount);
        Assert.Equal(1, january.BreachedCount);
        Assert.Equal(50d, january.ComplianceRate);
        Assert.Equal("AVAILABLE", january.Status);
        var february = Assert.Single(response.Sla.HistoricalTrends, item => item.Period == "2026-02");
        Assert.Equal(1, february.EligibleCount);
        Assert.Equal(1, february.CompliantCount);
        Assert.Equal(0, february.BreachedCount);
        Assert.Equal(100d, february.ComplianceRate);
        Assert.Equal("AVAILABLE", february.Status);
        var march = Assert.Single(response.Sla.HistoricalTrends, item => item.Period == "2026-03");
        Assert.Equal(0, march.EligibleCount);
        Assert.Null(march.ComplianceRate);
        Assert.Equal("NOT_AVAILABLE", march.Status);
    }

    [Fact]
    public async Task Report_ComputesCategoryContributionsAndMonthlyTrends()
    {
        await using var db = CreateContext();
        var januaryClosed = Ticket(1, TicketStatus.Clos, new DateTime(2026, 1, 2), TicketPriority.High);
        januaryClosed.CategorieId = (int)TicketCategory.HelpDeskSupport;
        var januaryOpen = Ticket(2, TicketStatus.Ouvert, new DateTime(2026, 1, 15), TicketPriority.High);
        januaryOpen.CategorieId = (int)TicketCategory.HelpDeskSupport;
        var februaryClosed = Ticket(3, TicketStatus.Clos, new DateTime(2026, 2, 1), TicketPriority.High);
        februaryClosed.CategorieId = (int)TicketCategory.Developpement;
        var marchOpen = Ticket(4, TicketStatus.Ouvert, new DateTime(2026, 3, 1), TicketPriority.High);
        marchOpen.CategorieId = (int)TicketCategory.Infrastructure;
        db.Tickets.AddRange(januaryClosed, januaryOpen, februaryClosed, marchOpen);
        await db.SaveChangesAsync();

        var response = await Report(db, new DateTime(2026, 1, 1), new DateTime(2026, 3, 31));

        Assert.Equal(3, response.Contributions.Count);
        Assert.Equal("HelpDeskSupport", response.Contributions[0].Category);
        Assert.Equal(2, response.Contributions[0].Count);
        Assert.Equal(50d, response.Contributions[0].Share);
        Assert.Equal(50d, response.Contributions[0].Contribution);
        Assert.Equal(1, response.Contributions[0].Rank);
        Assert.Equal(100d, response.Contributions.Sum(item => item.Share));
        Assert.Equal(100d, response.Contributions[^1].Contribution);
        Assert.Equal(3, response.Trends.Periods.Count);
        Assert.Equal("2026-01", response.Trends.Periods[0].Period);
        Assert.Equal(2, response.Trends.Periods[0].CreatedCount);
        Assert.Equal(1, response.Trends.Periods[0].ClosedCount);
        Assert.Equal("2026-02", response.Trends.Periods[1].Period);
        Assert.Equal(1, response.Trends.Periods[1].CreatedCount);
        Assert.Equal(1, response.Trends.Periods[1].ClosedCount);
    }

    [Fact]
    public async Task Report_CountsClosedTicketsByClosureMonthAcrossCreationMonths()
    {
        await using var db = CreateContext();
        var crossMonth = Ticket(1, TicketStatus.Clos, new DateTime(2026, 1, 31), TicketPriority.High);
        crossMonth.DateFermeture = new DateTime(2026, 3, 2, 12, 0, 0, DateTimeKind.Utc);
        db.Tickets.Add(crossMonth);
        await db.SaveChangesAsync();

        var response = await Report(db, new DateTime(2026, 1, 1), new DateTime(2026, 3, 31));

        var january = Assert.Single(response.Trends.Periods, item => item.Period == "2026-01");
        Assert.Equal(1, january.CreatedCount);
        Assert.Equal(0, january.ClosedCount);
        var march = Assert.Single(response.Trends.Periods, item => item.Period == "2026-03");
        Assert.Equal(0, march.CreatedCount);
        Assert.Equal(1, march.ClosedCount);
    }

    [Fact]
    public async Task Report_UsesFilteredCreationPopulationForClosureTrends()
    {
        await using var db = CreateContext();
        var createdAndClosedInPeriod = Ticket(1, TicketStatus.Clos, new DateTime(2026, 1, 10), TicketPriority.High);
        createdAndClosedInPeriod.DateFermeture = new DateTime(2026, 2, 5, 12, 0, 0, DateTimeKind.Utc);
        var createdInPeriodClosedOutside = Ticket(2, TicketStatus.Clos, new DateTime(2026, 1, 11), TicketPriority.High);
        createdInPeriodClosedOutside.DateFermeture = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc);
        var createdInPeriodStillOpen = Ticket(3, TicketStatus.Ouvert, new DateTime(2026, 1, 12), TicketPriority.High);
        var createdOutsideClosedInPeriod = Ticket(4, TicketStatus.Clos, new DateTime(2025, 12, 15), TicketPriority.High);
        createdOutsideClosedInPeriod.DateFermeture = new DateTime(2026, 2, 6, 12, 0, 0, DateTimeKind.Utc);
        var createdAndClosedOutside = Ticket(5, TicketStatus.Clos, new DateTime(2025, 12, 16), TicketPriority.High);
        createdAndClosedOutside.DateFermeture = new DateTime(2025, 12, 20, 12, 0, 0, DateTimeKind.Utc);
        db.Tickets.AddRange(
            createdAndClosedInPeriod,
            createdInPeriodClosedOutside,
            createdInPeriodStillOpen,
            createdOutsideClosedInPeriod,
            createdAndClosedOutside);
        await db.SaveChangesAsync();

        var response = await Report(db, new DateTime(2026, 1, 1), new DateTime(2026, 3, 31));

        var january = Assert.Single(response.Trends.Periods, item => item.Period == "2026-01");
        Assert.Equal(3, january.CreatedCount);
        Assert.Equal(0, january.ClosedCount);
        var february = Assert.Single(response.Trends.Periods, item => item.Period == "2026-02");
        Assert.Equal(0, february.CreatedCount);
        Assert.Equal(1, february.ClosedCount);
        Assert.DoesNotContain(response.Trends.Periods, item => item.Period == "2026-03");

        var activityChart = Assert.Single(
            response.NarrativeContext.Charts,
            item => item.ChartId == "activity-trends");
        Assert.Contains(activityChart.DataPoints, item => item.Label == "2026-02:closed" && item.Value == 1);
        Assert.Contains(activityChart.KeyFindings, item => item.Contains("DateCreation", StringComparison.Ordinal));
        Assert.Contains(activityChart.KeyFindings, item => item.Contains("DateFermeture", StringComparison.Ordinal));
        Assert.DoesNotContain(response.Insights, item => item.FindingType == "ACTIVITY_BACKLOG_GAP");
    }

    [Fact]
    public async Task Report_AppliesClosureDateBoundariesAsFromInclusiveToExclusive()
    {
        await using var db = CreateContext();
        var closesAtFrom = Ticket(1, TicketStatus.Clos, new DateTime(2026, 1, 2), TicketPriority.High);
        closesAtFrom.DateFermeture = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var closesAtToEnd = Ticket(2, TicketStatus.Clos, new DateTime(2026, 1, 3), TicketPriority.High);
        closesAtToEnd.DateFermeture = new DateTime(2026, 3, 31, 23, 59, 59, DateTimeKind.Utc);
        var closesAtToExclusive = Ticket(3, TicketStatus.Clos, new DateTime(2026, 1, 4), TicketPriority.High);
        closesAtToExclusive.DateFermeture = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc);
        db.Tickets.AddRange(closesAtFrom, closesAtToEnd, closesAtToExclusive);
        await db.SaveChangesAsync();

        var response = await Report(db, new DateTime(2026, 1, 1), new DateTime(2026, 3, 31));

        Assert.Equal(1, Assert.Single(response.Trends.Periods, item => item.Period == "2026-01").ClosedCount);
        Assert.Equal(1, Assert.Single(response.Trends.Periods, item => item.Period == "2026-03").ClosedCount);
        Assert.DoesNotContain(response.Trends.Periods, item => item.Period == "2026-04");
    }

    [Fact]
    public async Task Report_ContributionAndTrendsRespectSnapshotFiltersAndBoundary()
    {
        await using var db = CreateContext();
        var matching = Ticket(1, TicketStatus.Clos, new DateTime(2026, 1, 31, 23, 59, 59), TicketPriority.High);
        matching.CategorieId = (int)TicketCategory.HelpDeskSupport;
        var excludedByPriority = Ticket(2, TicketStatus.Clos, new DateTime(2026, 1, 31), TicketPriority.Low);
        excludedByPriority.CategorieId = (int)TicketCategory.Developpement;
        var excludedAtToExclusive = Ticket(3, TicketStatus.Clos, new DateTime(2026, 2, 1), TicketPriority.High);
        excludedAtToExclusive.CategorieId = (int)TicketCategory.Infrastructure;
        db.Tickets.AddRange(matching, excludedByPriority, excludedAtToExclusive);
        await db.SaveChangesAsync();

        var response = await new ReportService(new ReportDataQueryService(db)).GetReportAsync(
            new ReportRequestDto
            {
                From = new DateTime(2026, 1, 1),
                To = new DateTime(2026, 1, 31),
                TimeZone = "UTC",
                Priority = new[] { TicketPriority.High }
            });

        var contribution = Assert.Single(response.Contributions);
        Assert.Equal(1, contribution.Count);
        Assert.Equal(100d, contribution.Share);
        Assert.Equal(new[] { "2026-01" }, response.Trends.Periods.Select(item => item.Period));
    }

    [Fact]
    public async Task Report_ReturnsEmptyContributionAndTrendCollectionsForEmptyPopulation()
    {
        await using var db = CreateContext();

        var response = await Report(db, new DateTime(2026, 1, 1), new DateTime(2026, 1, 31));

        Assert.Empty(response.Contributions);
        Assert.Empty(response.Trends.Periods);
    }

    [Fact]
    public async Task Report_ReportsNoRatingsWhenNotesAreMissing()
    {
        await using var db = CreateContext();
        db.Tickets.Add(Ticket(1, TicketStatus.Ouvert, new DateTime(2026, 1, 1), TicketPriority.High));
        await db.SaveChangesAsync();

        var response = await Report(db, new DateTime(2026, 1, 1), new DateTime(2026, 1, 31));

        Assert.Null(response.Satisfaction.Real.Average);
        Assert.Contains(response.DataQuality, item => item.Code == "NO_RATINGS");
    }

    [Fact]
    public async Task Report_ComparesEquivalentPreviousPeriod()
    {
        await using var db = CreateContext();
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Ouvert, new DateTime(2026, 1, 30), TicketPriority.High),
            Ticket(2, TicketStatus.Ouvert, new DateTime(2026, 1, 31), TicketPriority.High),
            Ticket(3, TicketStatus.Ouvert, new DateTime(2026, 2, 1), TicketPriority.High),
            Ticket(4, TicketStatus.Ouvert, new DateTime(2026, 2, 2), TicketPriority.High),
            Ticket(5, TicketStatus.Ouvert, new DateTime(2026, 2, 3), TicketPriority.High));
        await db.SaveChangesAsync();

        var response = await Report(db, new DateTime(2026, 2, 1), new DateTime(2026, 2, 3));
        var total = FindKpi(response, "TotalTickets");

        Assert.Equal(3d, total.Value);
        Assert.Equal(2d, total.PreviousValue);
        Assert.Equal(1d, total.AbsoluteChange);
        Assert.Equal(50d, total.RelativeChangePercent);
        Assert.Equal("UP", total.Direction);
    }

    [Fact]
    public async Task Report_DoesNotProduceRelativeChangeWhenPreviousIsZero()
    {
        await using var db = CreateContext();
        db.Tickets.Add(Ticket(1, TicketStatus.Ouvert, new DateTime(2026, 2, 1), TicketPriority.High));
        await db.SaveChangesAsync();

        var response = await Report(db, new DateTime(2026, 2, 1), new DateTime(2026, 2, 3));
        var total = FindKpi(response, "TotalTickets");

        Assert.Equal(1d, total.Value);
        Assert.Equal(0d, total.PreviousValue);
        Assert.Equal(1d, total.AbsoluteChange);
        Assert.Null(total.RelativeChangePercent);
    }

    [Fact]
    public async Task Report_UsesAllDimensionFiltersForCurrentPeriod()
    {
        await using var db = CreateContext();
        var matching = Ticket(1, TicketStatus.Clos, new DateTime(2026, 1, 15), TicketPriority.High, 60);
        matching.CategorieId = (int)TicketCategory.HelpDeskSupport;
        matching.AgentPrincipalId = 7;
        db.Tickets.AddRange(
            matching,
            Ticket(2, TicketStatus.Clos, new DateTime(2026, 1, 15), TicketPriority.Low, 60));
        await db.SaveChangesAsync();

        var context = await new ReportDataQueryService(db).GetSnapshotAsync(
            new ReportRequestDto
            {
                From = new DateTime(2026, 1, 1),
                To = new DateTime(2026, 1, 31),
                Status = new[] { TicketStatus.Clos },
                Priority = new[] { TicketPriority.High },
                Category = new[] { TicketCategory.HelpDeskSupport },
                AgentId = 7
            },
            new DateTime(2026, 2, 1));

        Assert.Equal(1, context.TotalTickets);
    }

    [Fact]
    public async Task Report_ComputesWorkloadByAgentAndKeepsUnassignedTickets()
    {
        await using var db = CreateContext();
        var agentA = new Agent { Id = 7, Nom = "A", Prenom = "Agent", Email = "a@test", Telephone = "1", Role = "Support", Poste = "Support", Departement = "IT" };
        var agentB = new Agent { Id = 8, Nom = "B", Prenom = "Agent", Email = "b@test", Telephone = "2", Role = "Support", Poste = "Support", Departement = "IT" };
        db.Agents.AddRange(agentA, agentB);
        var first = Ticket(1, TicketStatus.Clos, new DateTime(2026, 1, 1), TicketPriority.High);
        first.AgentPrincipalId = agentA.Id;
        var second = Ticket(2, TicketStatus.Ouvert, new DateTime(2026, 1, 2), TicketPriority.High);
        second.AgentPrincipalId = agentA.Id;
        var third = Ticket(3, TicketStatus.Clos, new DateTime(2026, 1, 3), TicketPriority.High);
        third.AgentPrincipalId = agentB.Id;
        db.Tickets.AddRange(first, second, third, Ticket(4, TicketStatus.Ouvert, new DateTime(2026, 1, 4), TicketPriority.High));
        await db.SaveChangesAsync();

        var response = await Report(db, new DateTime(2026, 1, 1), new DateTime(2026, 1, 31));

        Assert.Equal(3, response.Workload.Agents.Count);
        var agent = Assert.Single(response.Workload.Agents, item => item.AgentId == 7);
        Assert.Equal(2, agent.ActiveTickets + agent.ClosedTickets);
        Assert.Equal(1, agent.ActiveTickets);
        Assert.Equal(1, agent.ClosedTickets);
        Assert.Equal(50d, agent.LoadShare);
        var unassigned = Assert.Single(response.Workload.Agents, item => item.AgentId is null);
        Assert.Equal("Unassigned", unassigned.Label);
        Assert.Equal(25d, unassigned.LoadShare);
    }

    [Fact]
    public async Task Report_WorkloadRespectsAllSnapshotFilters()
    {
        await using var db = CreateContext();
        var agent = new Agent { Id = 7, Nom = "A", Prenom = "Agent", Email = "a@test", Telephone = "1", Role = "Support", Poste = "Support", Departement = "IT" };
        db.Agents.Add(agent);
        var matching = Ticket(1, TicketStatus.Clos, new DateTime(2026, 1, 15), TicketPriority.High, 60);
        matching.AgentPrincipalId = agent.Id;
        matching.CategorieId = (int)TicketCategory.HelpDeskSupport;
        var outsideDate = Ticket(2, TicketStatus.Clos, new DateTime(2026, 2, 1), TicketPriority.High, 60);
        outsideDate.AgentPrincipalId = agent.Id;
        var outsideStatus = Ticket(3, TicketStatus.Ouvert, new DateTime(2026, 1, 15), TicketPriority.High);
        outsideStatus.AgentPrincipalId = agent.Id;
        var outsidePriority = Ticket(4, TicketStatus.Clos, new DateTime(2026, 1, 15), TicketPriority.Low, 60);
        outsidePriority.AgentPrincipalId = agent.Id;
        var outsideCategory = Ticket(5, TicketStatus.Clos, new DateTime(2026, 1, 15), TicketPriority.High, 60);
        outsideCategory.AgentPrincipalId = agent.Id;
        outsideCategory.CategorieId = (int)TicketCategory.Developpement;
        var outsideAgent = Ticket(6, TicketStatus.Clos, new DateTime(2026, 1, 15), TicketPriority.High, 60);
        outsideAgent.AgentPrincipalId = 8;
        db.Tickets.AddRange(matching, outsideDate, outsideStatus, outsidePriority, outsideCategory, outsideAgent);
        await db.SaveChangesAsync();

        var response = await new ReportService(new ReportDataQueryService(db)).GetReportAsync(
            new ReportRequestDto
            {
                From = new DateTime(2026, 1, 1),
                To = new DateTime(2026, 1, 31),
                Status = new[] { TicketStatus.Clos },
                Priority = new[] { TicketPriority.High },
                Category = new[] { TicketCategory.HelpDeskSupport },
                AgentId = agent.Id
            });

        var workload = Assert.Single(response.Workload.Agents);
        Assert.Equal(agent.Id, workload.AgentId);
        Assert.Equal(1, workload.ActiveTickets + workload.ClosedTickets);
        Assert.Equal(100d, workload.LoadShare);
        var contribution = Assert.Single(response.Contributions);
        Assert.Equal(1, contribution.Count);
        var trend = Assert.Single(response.Trends.Periods);
        Assert.Equal("2026-01", trend.Period);
        Assert.Equal(1, trend.CreatedCount);
        Assert.Equal(1, trend.ClosedCount);
    }

    [Fact]
    public async Task Report_UsesNoComparisonWhenCurrentMetricIsUnavailable()
    {
        await using var db = CreateContext();
        db.Tickets.Add(Ticket(1, TicketStatus.Clos, new DateTime(2026, 1, 30), TicketPriority.High, 100));
        await db.SaveChangesAsync();

        var response = await Report(db, new DateTime(2026, 2, 1), new DateTime(2026, 2, 3));
        var average = FindKpi(response, "AverageResolutionTime");

        Assert.Null(average.Value);
        Assert.Equal(100d, average.PreviousValue);
        Assert.Null(average.AbsoluteChange);
        Assert.Null(average.RelativeChangePercent);
        Assert.Equal("NO_COMPARISON", average.Direction);
    }

    [Fact]
    public async Task Report_UsesNoComparisonWhenOnlyFromOrToIsProvided()
    {
        await using var db = CreateContext();
        db.Tickets.Add(Ticket(1, TicketStatus.Ouvert, new DateTime(2026, 1, 31), TicketPriority.High));
        await db.SaveChangesAsync();

        var fromOnly = await new ReportService(new ReportDataQueryService(db)).GetReportAsync(
            new ReportRequestDto { From = new DateTime(2026, 2, 1) });
        var toOnly = await new ReportService(new ReportDataQueryService(db)).GetReportAsync(
            new ReportRequestDto { To = new DateTime(2026, 1, 31) });

        Assert.Equal("NO_COMPARISON", FindKpi(fromOnly, "TotalTickets").Direction);
        Assert.Null(FindKpi(fromOnly, "TotalTickets").PreviousValue);
        Assert.Equal("NO_COMPARISON", FindKpi(toOnly, "TotalTickets").Direction);
        Assert.Null(FindKpi(toOnly, "TotalTickets").PreviousValue);
    }

    [Fact]
    public void ReportKpiService_DirectionsHandleZeroAndStableComparisons()
    {
        var service = new ReportKpiService();

        var up = FindKpi(service.Calculate(Context(1), Context(0)).Items, "TotalTickets");
        var down = FindKpi(service.Calculate(Context(0), Context(1)).Items, "TotalTickets");
        var stable = FindKpi(service.Calculate(Context(1), Context(1)).Items, "TotalTickets");
        var currentUnavailable = FindKpi(service.Calculate(Context(1, null), Context(1, 100)).Items, "AverageResolutionTime");
        var previousUnavailable = FindKpi(service.Calculate(Context(1, 100), null).Items, "AverageResolutionTime");

        Assert.Equal((double?)1, up.AbsoluteChange);
        Assert.Null(up.RelativeChangePercent);
        Assert.Equal("UP", up.Direction);
        Assert.Equal((double?)-1, down.AbsoluteChange);
        Assert.Equal(-100d, down.RelativeChangePercent);
        Assert.Equal("DOWN", down.Direction);
        Assert.Equal("STABLE", stable.Direction);
        Assert.Equal("NO_COMPARISON", currentUnavailable.Direction);
        Assert.Equal("NO_COMPARISON", previousUnavailable.Direction);
    }

    [Fact]
    public async Task Query_RejectsUnsupportedTimezoneAndReversedPeriod()
    {
        await using var db = CreateContext();
        var service = new ReportDataQueryService(db);

        await Assert.ThrowsAsync<ArgumentException>(() => service.GetSnapshotAsync(
            new ReportRequestDto { TimeZone = "Europe/Paris" }, DateTime.UtcNow));
        await Assert.ThrowsAsync<ArgumentException>(() => service.GetSnapshotAsync(
            new ReportRequestDto { From = DateTime.UtcNow, To = DateTime.UtcNow.AddDays(-1) }, DateTime.UtcNow));
    }

    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static Ticket Ticket(int id, TicketStatus status, DateTime created, TicketPriority priority)
        => Ticket(id, status, created, priority, null, null);

    private static Ticket Ticket(
        int id,
        TicketStatus status,
        DateTime created,
        TicketPriority priority,
        double? durationMinutes = null,
        int? note = null)
    {
        return new Ticket
        {
            Id = id,
            Titre = $"Ticket {id}",
            Description = "Test",
            ClientId = 1,
            Statut = status,
            Priorite = priority,
            CategorieId = (int)TicketCategory.HelpDeskSupport,
            DateCreation = DateTime.SpecifyKind(created, DateTimeKind.Utc),
            DateFermeture = status == TicketStatus.Clos
                ? DateTime.SpecifyKind(created.AddHours(1), DateTimeKind.Utc)
                : null,
            DureeReelleMinutes = durationMinutes,
            Note = note
        };
    }

    private static async Task<ReportResponseDto> Report(
        AppDbContext db,
        DateTime from,
        DateTime to)
        => await new ReportService(new ReportDataQueryService(db)).GetReportAsync(
            new ReportRequestDto { From = from, To = to, TimeZone = "UTC" });

    private static ReportKpiDto FindKpi(ReportResponseDto response, string key)
        => Assert.Single(response.Kpis.Items, item => item.Key == key);

    private static ReportDataContext Context(int total, double? average = null)
        => new()
        {
            ReferenceTime = DateTime.UtcNow,
            RequestedFrom = null,
            RequestedTo = null,
            TotalTickets = total,
            ActiveTickets = total,
            ClosedTickets = 0,
            TicketsWithNotes = 0,
            ValidResolutionDurationCount = average.HasValue ? 1 : 0,
            CappedDurations = 0,
            AverageResolutionMinutes = null,
            AverageSatisfaction = null,
            ValidResolutionDurations = Array.Empty<double>(),
            Workload = Array.Empty<ReportWorkloadData>()
        };

    private static ReportKpiDto FindKpi(IReadOnlyList<ReportKpiDto> items, string key)
        => Assert.Single(items, item => item.Key == key);
}
