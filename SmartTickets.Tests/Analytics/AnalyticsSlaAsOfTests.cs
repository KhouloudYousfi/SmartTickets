using Microsoft.EntityFrameworkCore;
using SmartTickets.Core.DTOs.Report;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.Services;

namespace SmartTickets.Tests.Analytics;

public sealed class AnalyticsSlaAsOfTests
{
    [Fact]
    public async Task GetAnalyticsSummaryAsync_UsesObservedClosuresAtReferenceAndExcludesLaterEvents()
    {
        await using var db = CreateContext();
        var reference = new DateTime(2026, 3, 15, 12, 0, 0, DateTimeKind.Utc);
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Test client",
            MaxHeuresTraitementTicket = 1m
        });
        db.Tickets.AddRange(
            ClosedTicket(1, reference.AddDays(-1), 61),
            ClosedTicket(2, reference.AddDays(-1), 60),
            ClosedTicket(3, reference, 120),
            ClosedTicket(4, reference.AddDays(1), 120),
            ClosedTicket(5, reference.AddDays(-1), null));
        await db.SaveChangesAsync();

        var result = await new ReportDataQueryService(db).GetAnalyticsSummaryAsync(
            new ReportRequestDto { TimeZone = "UTC" },
            reference);

        Assert.Equal(3, result.Sla.TotalEligibleTickets);
        Assert.Equal(2, result.Sla.BreachedCount);
        Assert.Equal(1, result.Sla.CompliantCount);
        Assert.Equal(100d / 3d, result.Sla.ComplianceRate!.Value, precision: 6);
    }

    [Fact]
    public async Task GetAnalyticsSummaryAsync_LeavesEmptyObservedPopulationUnavailable()
    {
        await using var db = CreateContext();
        var reference = new DateTime(2026, 3, 15, 12, 0, 0, DateTimeKind.Utc);
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Test client",
            MaxHeuresTraitementTicket = 1m
        });
        db.Tickets.Add(ClosedTicket(1, reference.AddTicks(1), 61));
        await db.SaveChangesAsync();

        var result = await new ReportDataQueryService(db).GetAnalyticsSummaryAsync(
            new ReportRequestDto { TimeZone = "UTC" },
            reference);

        Assert.Equal(0, result.Sla.TotalEligibleTickets);
        Assert.Equal(0, result.Sla.BreachedCount);
        Assert.Equal(0, result.Sla.CompliantCount);
        Assert.Null(result.Sla.ComplianceRate);
    }

    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static Ticket ClosedTicket(int id, DateTime closedAt, double? durationMinutes) =>
        new()
        {
            Id = id,
            Titre = $"Ticket {id}",
            Description = "Test",
            ClientId = 1,
            CategorieId = (int)TicketCategory.HelpDeskSupport,
            Priorite = TicketPriority.High,
            Statut = TicketStatus.Clos,
            DateCreation = closedAt.AddDays(-2),
            DateFermeture = closedAt,
            DureeReelleMinutes = durationMinutes
        };
}
