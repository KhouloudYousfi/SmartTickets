using Microsoft.EntityFrameworkCore;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.ML;
using SmartTickets.ML.Interfaces;

namespace SmartTickets.Tests.ML;

public sealed class MetricsProviderPointInTimeTests
{
    [Fact]
    public async Task AgentProvider_ExcludesFutureAndExcludedTickets()
    {
        await using var db = CreateContext();
        db.Tickets.AddRange(
            Ticket(1, new DateTime(2024, 1, 1), TicketStatus.Clos, 60, agentId: 7),
            Ticket(2, new DateTime(2024, 1, 10), TicketStatus.Clos, 120, agentId: 7, duration: 120),
            Ticket(3, new DateTime(2024, 2, 1), TicketStatus.Clos, 180, agentId: 7),
            Ticket(4, new DateTime(2024, 1, 5), TicketStatus.Ouvert, null, agentId: 7));
        await db.SaveChangesAsync();

        var provider = new AgentMetricsProvider(db);
        var metrics = await provider.GetMetricsAsync(
            agentId: 7,
            asOf: new DateTime(2024, 1, 20),
            excludeTicketId: 1);

        Assert.Equal(120f, metrics.AvgResolutionMin);
        Assert.Equal(1f, metrics.OpenTickets);
    }

    [Fact]
    public async Task AgentProvider_UsesEventDatesInsteadOfCurrentStatus()
    {
        await using var db = CreateContext();
        var asOf = new DateTime(2024, 1, 20);
        var resolvedBefore = Ticket(1, asOf.AddDays(-3), TicketStatus.Ouvert, 45, agentId: 7, duration: 45);
        resolvedBefore.DateFermeture = asOf.AddDays(-1);
        var resolvedAfter = Ticket(2, asOf.AddDays(-2), TicketStatus.Clos, 90, agentId: 7, duration: 90);
        resolvedAfter.DateFermeture = asOf.AddDays(1);
        var createdAtAsOf = Ticket(3, asOf, TicketStatus.Ouvert, null, agentId: 7);
        createdAtAsOf.DateFermeture = null;
        var createdInFuture = Ticket(4, asOf.AddTicks(1), TicketStatus.Clos, 120, agentId: 7);
        db.Tickets.AddRange(resolvedBefore, resolvedAfter, createdAtAsOf, createdInFuture);
        await db.SaveChangesAsync();

        var provider = new AgentMetricsProvider(db);
        var metrics = await provider.GetMetricsAsync(7, asOf);

        Assert.Equal(2f, metrics.OpenTickets);
        Assert.Equal(1f, metrics.Experience);
        Assert.Equal(45f, metrics.AvgResolutionMin);
        Assert.Equal(0.25f, metrics.Velocity);
    }

    [Fact]
    public async Task CollaboratorProvider_IncludesCreationAtAsOfAndDoesNotReconstructUnprovenTimeSpent()
    {
        await using var db = CreateContext();
        var asOf = new DateTime(2024, 1, 20);
        db.Tickets.AddRange(
            Ticket(1, asOf.AddDays(-1), TicketStatus.Clos, 60, agentId: 7, duration: 30),
            Ticket(2, asOf, TicketStatus.Clos, 120, agentId: 7, duration: 90));
        db.TicketCollaborateurs.AddRange(
            new TicketCollaborateur { TicketId = 1, AgentId = 7, TempsPasseMinutes = 30 },
            new TicketCollaborateur { TicketId = 2, AgentId = 7, TempsPasseMinutes = 90 });
        await db.SaveChangesAsync();

        var provider = new CollaboratorMetricsProvider(db);
        var metrics = await provider.GetMetricsAsync([7], asOf);

        Assert.Equal(0f, metrics.TempsPasseMoyen);
        Assert.Equal(1f, metrics.Experience);
        Assert.Equal(30f, metrics.AvgResolutionMin);
    }

    [Fact]
    public async Task CollaboratorProvider_AppliesEachLandmarksAsOfToSharedAgentEvents()
    {
        await using var db = CreateContext();
        var creation = new DateTime(2024, 1, 1);
        var linkedHistory = Ticket(1, creation.AddDays(-5), TicketStatus.Clos, 60, agentId: 7, duration: 30);
        linkedHistory.DateFermeture = creation.AddDays(1);
        var evaluated = Ticket(2, creation, TicketStatus.Clos, 120, agentId: 7, duration: 120);
        evaluated.DateFermeture = creation.AddDays(3);
        db.Tickets.AddRange(linkedHistory, evaluated);
        db.TicketCollaborateurs.Add(new TicketCollaborateur
        {
            TicketId = evaluated.Id,
            AgentId = 7,
            TempsPasseMinutes = 999
        });
        await db.SaveChangesAsync();

        var provider = new CollaboratorMetricsProvider(db);
        var at10 = await provider.GetMetricsAsync([7], creation.AddDays(0.5));
        var at50 = await provider.GetMetricsAsync([7], creation.AddDays(2));
        var at90 = await provider.GetMetricsAsync([7], creation.AddDays(4));

        Assert.Equal(2f, at10.OpenTickets);
        Assert.Equal(0f, at10.Experience);
        Assert.Equal(1f, at50.OpenTickets);
        Assert.Equal(1f, at50.Experience);
        Assert.Equal(30f, at50.AvgResolutionMin);
        Assert.Equal(0.25f, at50.Velocity);
        Assert.Equal(2f, at90.Experience);
        Assert.Equal(0f, at90.OpenTickets);
        Assert.Equal(75f, at90.AvgResolutionMin);
        Assert.Equal(0.5f, at90.Velocity);
        Assert.Equal(0f, at10.TempsPasseMoyen);
        Assert.Equal(0f, at50.TempsPasseMoyen);
        Assert.Equal(0f, at90.TempsPasseMoyen);
    }

    [Fact]
    public async Task SatisfactionProvider_UsesEligibleExistingNotesForHistoricalMetrics()
    {
        await using var db = CreateContext();
        db.Tickets.AddRange(
            Ticket(1, new DateTime(2024, 1, 1), TicketStatus.Clos, 4, clientId: 10, agentId: 7, categorieId: 2),
            Ticket(2, new DateTime(2024, 1, 10), TicketStatus.Clos, 2, clientId: 10, agentId: 7, categorieId: 3),
            Ticket(3, new DateTime(2024, 1, 20), TicketStatus.Clos, 5, clientId: 10, agentId: 7, categorieId: 2),
            Ticket(4, new DateTime(2024, 1, 10), TicketStatus.Clos, 1, clientId: 11, agentId: 7, categorieId: 2),
            Ticket(5, new DateTime(2024, 1, 1), TicketStatus.Ouvert, 5, clientId: 10, agentId: 7, categorieId: 2));
        await db.SaveChangesAsync();

        var provider = new SatisfactionHistoricalMetricsProvider(db);
        var metrics = await provider.GetMetricsAsync(
            clientId: 10,
            agentId: 7,
            categorieId: 2,
            asOf: new DateTime(2024, 1, 20),
            excludeTicketId: 1);

        Assert.Equal(1f, metrics.ClientNombreTicketsPrecedents);
        Assert.Equal(2f, metrics.ClientNoteMoyenne);
        Assert.Equal(1f, metrics.ClientHistoriqueDisponible);
        Assert.Equal(2f, metrics.AgentNombreTicketsPrecedents);
        Assert.Equal(1.5f, metrics.AgentNoteMoyenne);
        Assert.Equal(1f, metrics.AgentHistoriqueDisponible);
        Assert.Equal(1f, metrics.CategorieNombreTicketsPrecedents);
        Assert.Equal(1f, metrics.CategorieNoteMoyenne);
        Assert.Equal(1f, metrics.CategorieHistoriqueDisponible);
    }

    [Fact]
    public async Task SatisfactionProvider_UsesNotesClosedByAsOfAndExcludesCurrentAndFutureTickets()
    {
        await using var db = CreateContext();
        var asOf = new DateTime(2024, 1, 20);
        var closedBefore = Ticket(1, new DateTime(2024, 1, 1), TicketStatus.Clos, 4, clientId: 10, agentId: 7, categorieId: 2);
        closedBefore.DateFermeture = new DateTime(2024, 1, 19);
        var closedAfter = Ticket(2, new DateTime(2024, 1, 2), TicketStatus.Clos, 1, clientId: 10, agentId: 7, categorieId: 2);
        closedAfter.DateFermeture = new DateTime(2024, 1, 21);
        var currentTicket = Ticket(3, new DateTime(2024, 1, 3), TicketStatus.Clos, 5, clientId: 10, agentId: 7, categorieId: 2);
        currentTicket.DateFermeture = new DateTime(2024, 1, 4);
        var closedAtAsOf = Ticket(4, new DateTime(2024, 1, 4), TicketStatus.Clos, 2, clientId: 10, agentId: 7, categorieId: 2);
        closedAtAsOf.DateFermeture = asOf;
        db.Tickets.AddRange(closedBefore, closedAfter, currentTicket, closedAtAsOf);
        await db.SaveChangesAsync();

        var provider = new SatisfactionHistoricalMetricsProvider(db);
        var metrics = await provider.GetMetricsAsync(10, 7, 2, asOf, excludeTicketId: 3);

        Assert.Equal(2f, metrics.ClientNombreTicketsPrecedents);
        Assert.Equal(3f, metrics.ClientNoteMoyenne);
        Assert.Equal(1f, metrics.ClientHistoriqueDisponible);
        Assert.Equal(2f, metrics.AgentNombreTicketsPrecedents);
        Assert.Equal(3f, metrics.AgentNoteMoyenne);
        Assert.Equal(1f, metrics.AgentHistoriqueDisponible);
        Assert.Equal(2f, metrics.CategorieNombreTicketsPrecedents);
        Assert.Equal(3f, metrics.CategorieNoteMoyenne);
        Assert.Equal(1f, metrics.CategorieHistoriqueDisponible);

        var empty = await provider.GetMetricsAsync(99, null, 99, asOf);
        Assert.Equal(0f, empty.ClientNombreTicketsPrecedents);
        Assert.Equal(0f, empty.ClientNoteMoyenne);
        Assert.Equal(0f, empty.ClientHistoriqueDisponible);
        Assert.Equal(0f, empty.AgentNombreTicketsPrecedents);
        Assert.Equal(0f, empty.AgentHistoriqueDisponible);
        Assert.Equal(0f, empty.CategorieNombreTicketsPrecedents);
        Assert.Equal(0f, empty.CategorieHistoriqueDisponible);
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
        DateTime created,
        TicketStatus status,
        int? note,
        int clientId = 10,
        int? agentId = null,
        int categorieId = 1,
        double? duration = null)
    {
        return new Ticket
        {
            Id = id,
            Titre = $"Ticket {id}",
            Description = "Test",
            DateCreation = created,
            Statut = status,
            Note = note,
            ClientId = clientId,
            AgentPrincipalId = agentId,
            CategorieId = categorieId,
            DateFermeture = status == TicketStatus.Clos ? created.AddDays(1) : null,
            DureeReelleMinutes = duration ?? (status == TicketStatus.Clos ? 60 : null)
        };
    }
}
