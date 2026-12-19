using Microsoft.EntityFrameworkCore;
using SmartTickets.Core.DTOs.Report;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.Services;

namespace SmartTickets.Tests.Analytics;

public sealed class AnalyticsReportSummaryTests
{
    [Fact]
    public async Task AnalyticsSummary_MatchesDisplayedFieldsFromFullReportAcrossFilters()
    {
        await using var db = CreateContext();
        var agent = new Agent
        {
            Id = 1,
            Nom = "Lovelace",
            Prenom = "Ada",
            Email = "ada@example.test",
            Telephone = "000",
            Role = "Agent",
            Poste = "Support",
            Departement = "Helpdesk"
        };
        var otherAgent = new Agent
        {
            Id = 2,
            Nom = "Hopper",
            Prenom = "Grace",
            Email = "grace@example.test",
            Telephone = "000",
            Role = "Agent",
            Poste = "Support",
            Departement = "Helpdesk"
        };
        var compliantClient = new Companies { Id = 1, RaisonSociale = "Compliant", MaxHeuresTraitementTicket = 2 };
        var missingThresholdClient = new Companies { Id = 2, RaisonSociale = "Missing threshold" };
        var invalidThresholdClient = new Companies { Id = 3, RaisonSociale = "Invalid threshold", MaxHeuresTraitementTicket = 0 };
        db.Agents.AddRange(agent, otherAgent);
        db.Companies.AddRange(compliantClient, missingThresholdClient, invalidThresholdClient);
        db.Tickets.AddRange(
            Ticket(1, compliantClient, agent, TicketCategory.HelpDeskSupport, TicketPriority.High,
                new DateTime(2026, 1, 2), TicketStatus.Clos, 60, 5),
            Ticket(2, compliantClient, agent, TicketCategory.Developpement, TicketPriority.High,
                new DateTime(2026, 1, 3), TicketStatus.Clos, 180, 3),
            Ticket(3, missingThresholdClient, null, TicketCategory.Developpement, TicketPriority.Medium,
                new DateTime(2026, 1, 4), TicketStatus.Clos, 45, null),
            Ticket(4, invalidThresholdClient, otherAgent, TicketCategory.Infrastructure, TicketPriority.High,
                new DateTime(2026, 1, 5), TicketStatus.Clos, 30, 3),
            Ticket(5, compliantClient, agent, TicketCategory.HelpDeskSupport, TicketPriority.High,
                new DateTime(2026, 1, 31, 23, 59, 59), TicketStatus.Ouvert, null, 4),
            Ticket(6, compliantClient, agent, TicketCategory.HelpDeskSupport, TicketPriority.High,
                new DateTime(2026, 2, 1), TicketStatus.Clos, 30, 1),
            Ticket(7, compliantClient, agent, TicketCategory.HelpDeskSupport, TicketPriority.High,
                new DateTime(2026, 1, 6), TicketStatus.Clos, 30, 0),
            Ticket(8, compliantClient, agent, TicketCategory.HelpDeskSupport, TicketPriority.High,
                new DateTime(2026, 1, 7), TicketStatus.Clos, 30, -1),
            Ticket(9, compliantClient, agent, TicketCategory.HelpDeskSupport, TicketPriority.High,
                new DateTime(2026, 1, 8), TicketStatus.Clos, 30, 6));
        await db.SaveChangesAsync();

        var queryService = new ReportDataQueryService(db);
        var referenceTime = DateTime.UtcNow;
        var requests = new[]
        {
            new ReportRequestDto
            {
                From = new DateTime(2026, 1, 1),
                To = new DateTime(2026, 1, 31),
                Priority = new[] { TicketPriority.High }
            },
            new ReportRequestDto
            {
                From = new DateTime(2026, 1, 3),
                To = new DateTime(2026, 1, 5),
                Category = new[] { TicketCategory.Developpement, TicketCategory.Infrastructure }
            },
            new ReportRequestDto
            {
                From = new DateTime(2026, 3, 1),
                To = new DateTime(2026, 3, 31)
            }
        };

        foreach (var request in requests)
        {
            var summary = await queryService.GetAnalyticsSummaryAsync(request, referenceTime);
            var fullReport = await new ReportService(queryService).GetReportAsync(request);

            Assert.Equal(
                fullReport.Workload.Agents.Select(item => (item.AgentId, item.Label, item.ActiveTickets, item.ClosedTickets)),
                summary.Workload.Agents.Select(item => (item.AgentId, item.Label, item.ActiveTickets, item.ClosedTickets)));
            Assert.Equal(
                fullReport.Contributions.Select(item => (item.Category, item.Count, item.Contribution)),
                summary.Contributions.Select(item => (item.Category, item.Count, item.Contribution)));
            Assert.Equal(fullReport.Sla.CompliantCount, summary.Sla.CompliantCount);
            Assert.Equal(fullReport.Sla.BreachedCount, summary.Sla.BreachedCount);
            Assert.Equal(fullReport.Sla.TotalEligibleTickets, summary.Sla.TotalEligibleTickets);
            Assert.Equal(fullReport.Sla.ComplianceRate, summary.Sla.ComplianceRate);
            Assert.Equal(fullReport.Sla.MissingThresholdCount, summary.Sla.MissingThresholdCount);
            Assert.Equal(fullReport.Sla.InvalidThresholdCount, summary.Sla.InvalidThresholdCount);
            Assert.Equal(fullReport.Satisfaction.Real.NoteCount, summary.Satisfaction.Real.NoteCount);
            Assert.Equal(fullReport.Satisfaction.Real.Average, summary.Satisfaction.Real.Average);
            Assert.Equal(fullReport.Satisfaction.Real.Median, summary.Satisfaction.Real.Median);
            Assert.Equal(
                fullReport.Satisfaction.Real.Distribution.Select(item => (item.Note, item.Count)),
                summary.Satisfaction.Real.Distribution.Select(item => (item.Note, item.Count)));
        }

        var januarySummary = await queryService.GetAnalyticsSummaryAsync(requests[0], referenceTime);
        Assert.Equal(3, januarySummary.Satisfaction.Real.NoteCount);
        Assert.Equal(11d / 3d, januarySummary.Satisfaction.Real.Average);
        Assert.Equal(3d, januarySummary.Satisfaction.Real.Median);
        Assert.Equal(new[] { (3, 2), (5, 1) },
            januarySummary.Satisfaction.Real.Distribution
                .Select(item => (item.Note, item.Count)));
    }

    [Fact]
    public async Task AnalyticsSummary_PreservesUnassignedWorkloadAndNullSatisfactionForEmptyData()
    {
        await using var db = CreateContext();
        var client = new Companies { Id = 1, RaisonSociale = "No threshold" };
        db.Companies.Add(client);
        db.Tickets.Add(Ticket(
            1,
            client,
            agent: null,
            TicketCategory.HelpDeskSupport,
            TicketPriority.Medium,
            new DateTime(2026, 1, 1),
            TicketStatus.Clos,
            durationMinutes: 10,
            note: null));
        await db.SaveChangesAsync();

        var summary = await new ReportDataQueryService(db).GetAnalyticsSummaryAsync(
            new ReportRequestDto { From = new DateTime(2026, 2, 1), To = new DateTime(2026, 2, 28) },
            DateTime.UtcNow);

        Assert.Empty(summary.Workload.Agents);
        Assert.Empty(summary.Contributions);
        Assert.Equal(0, summary.Sla.TotalEligibleTickets);
        Assert.Null(summary.Sla.ComplianceRate);
        Assert.Equal(0, summary.Sla.MissingThresholdCount);
        Assert.Equal(0, summary.Sla.InvalidThresholdCount);
        Assert.Equal(0, summary.Satisfaction.Real.NoteCount);
        Assert.Null(summary.Satisfaction.Real.Average);
        Assert.Null(summary.Satisfaction.Real.Median);
        Assert.Empty(summary.Satisfaction.Real.Distribution);
    }

    [Fact]
    public async Task AnalyticsSummary_ExcludesTicketsCreatedAfterReferenceTimeAcrossSummaryFields()
    {
        await using var db = CreateContext();
        var agent = new Agent
        {
            Id = 1,
            Nom = "Lovelace",
            Prenom = "Ada",
            Email = "ada@example.test",
            Telephone = "000",
            Role = "Agent",
            Poste = "Support",
            Departement = "Helpdesk"
        };
        var client = new Companies { Id = 1, RaisonSociale = "As-of client", MaxHeuresTraitementTicket = 2 };
        db.Agents.Add(agent);
        db.Companies.Add(client);
        var referenceTime = new DateTime(2026, 1, 15, 12, 0, 0, DateTimeKind.Utc);
        db.Tickets.AddRange(
            Ticket(1, client, agent, TicketCategory.HelpDeskSupport, TicketPriority.Medium,
                referenceTime.AddHours(-1), TicketStatus.Ouvert, null, null),
            Ticket(2, client, agent, TicketCategory.Developpement, TicketPriority.Medium,
                referenceTime, TicketStatus.Clos, 60, 4),
            Ticket(3, client, agent, TicketCategory.Infrastructure, TicketPriority.Medium,
                referenceTime.AddTicks(1), TicketStatus.Clos, 30, 1),
            Ticket(4, client, agent, TicketCategory.HelpDeskSupport, TicketPriority.Medium,
                referenceTime.AddHours(-1), TicketStatus.Clos, 60, 5));
        await db.SaveChangesAsync();

        var summary = await new ReportDataQueryService(db).GetAnalyticsSummaryAsync(
            new ReportRequestDto
            {
                From = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                To = new DateTime(2026, 1, 31, 0, 0, 0, DateTimeKind.Utc),
                TimeZone = "UTC"
            },
            referenceTime);

        var workload = Assert.Single(summary.Workload.Agents);
        Assert.Equal(1, workload.AgentId);
        Assert.Equal(1, workload.ActiveTickets);
        Assert.Equal(1, workload.ClosedTickets);
        Assert.Equal(new[] { nameof(TicketCategory.HelpDeskSupport), nameof(TicketCategory.Developpement) },
            summary.Contributions.Select(item => item.Category));
        Assert.Equal(3, summary.Contributions.Sum(item => item.Count));
        Assert.Equal(1, summary.Satisfaction.Real.Population);
        Assert.Equal(1, summary.Satisfaction.Real.NoteCount);
        Assert.Equal(new[] { (5, 1) },
            summary.Satisfaction.Real.Distribution.Select(item => (item.Note, item.Count)));
        Assert.Equal(1, summary.Sla.TotalEligibleTickets);
    }

    [Fact]
    public async Task AnalyticsSummary_ConvertsFromOnlyTunisDateToUtcBoundary()
    {
        await using var db = CreateContext();
        var client = new Companies { Id = 1, RaisonSociale = "Boundary client" };
        db.Companies.Add(client);
        db.Tickets.AddRange(
            Ticket(1, client, null, TicketCategory.HelpDeskSupport, TicketPriority.Medium,
                new DateTime(2026, 3, 1, 22, 59, 59, DateTimeKind.Utc), TicketStatus.Ouvert, null, null),
            Ticket(2, client, null, TicketCategory.HelpDeskSupport, TicketPriority.Medium,
                new DateTime(2026, 3, 1, 23, 0, 0, DateTimeKind.Utc), TicketStatus.Ouvert, null, null));
        await db.SaveChangesAsync();

        var summary = await new ReportDataQueryService(db).GetAnalyticsSummaryAsync(
            new ReportRequestDto
            {
                From = new DateTime(2026, 3, 2),
                TimeZone = ReportPeriodHelper.DefaultTimeZone
            },
            new DateTime(2026, 3, 3, 0, 0, 0, DateTimeKind.Utc));

        Assert.Equal(1, summary.Contributions.Sum(item => item.Count));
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
        Companies client,
        Agent? agent,
        TicketCategory category,
        TicketPriority priority,
        DateTime created,
        TicketStatus status,
        double? durationMinutes,
        int? note)
        => new()
        {
            Id = id,
            Titre = $"Ticket {id}",
            Description = "Analytics summary test",
            ClientId = client.Id,
            Client = client,
            AgentPrincipalId = agent?.Id,
            AgentPrincipal = agent,
            CategorieId = (int)category,
            Priorite = priority,
            DateCreation = DateTime.SpecifyKind(created, DateTimeKind.Utc),
            Statut = status,
            DateFermeture = status == TicketStatus.Clos
                ? DateTime.SpecifyKind(created.AddHours(1), DateTimeKind.Utc)
                : null,
            DureeReelleMinutes = durationMinutes,
            Note = note
        };
}
