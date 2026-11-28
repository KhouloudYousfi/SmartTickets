using Microsoft.EntityFrameworkCore;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.ML;
using SmartTickets.ML.Interfaces;

namespace SmartTickets.Tests.ML;

public sealed class SatisfactionHistoricalMetricsProviderTests
{
    [Fact]
    public async Task GetMetricsAsync_UsesPriorClosedTicketNotesForClientAgentAndCategory()
    {
        await using var db = CreateContext();
        var asOf = new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc);
        db.Tickets.AddRange(
            Ticket(1, 10, 7, 3, asOf.AddDays(-10), asOf.AddDays(-2), 5),
            Ticket(2, 20, 7, 8, asOf.AddDays(-8), asOf.AddDays(-1), 3),
            Ticket(3, 30, 9, 3, asOf.AddDays(-7), asOf.AddDays(-3), 4),
            Ticket(4, 10, 7, 3, asOf.AddDays(-6), asOf.AddDays(-1), 0),
            Ticket(5, 10, 7, 3, asOf.AddDays(-5), asOf.AddDays(-1), -2),
            Ticket(6, 10, 7, 3, asOf.AddDays(-4), asOf.AddDays(-1), 6));
        await db.SaveChangesAsync();

        var metrics = await new SatisfactionHistoricalMetricsProvider(db)
            .GetMetricsAsync(clientId: 10, agentId: 7, categorieId: 3, asOf);

        Assert.Equal(1f, metrics.ClientNombreTicketsPrecedents);
        Assert.Equal(5f, metrics.ClientNoteMoyenne);
        Assert.Equal(1f, metrics.ClientHistoriqueDisponible);
        Assert.Equal(2f, metrics.AgentNombreTicketsPrecedents);
        Assert.Equal(4f, metrics.AgentNoteMoyenne);
        Assert.Equal(1f, metrics.AgentHistoriqueDisponible);
        Assert.Equal(2f, metrics.CategorieNombreTicketsPrecedents);
        Assert.Equal(4.5f, metrics.CategorieNoteMoyenne);
        Assert.Equal(1f, metrics.CategorieHistoriqueDisponible);
    }

    [Fact]
    public async Task GetMetricsAsync_ExcludesCurrentFutureAndUnratedTickets()
    {
        await using var db = CreateContext();
        var asOf = new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc);
        db.Tickets.AddRange(
            Ticket(1, 10, 7, 3, asOf.AddDays(-5), asOf.AddDays(-1), 4),
            Ticket(2, 10, 7, 3, asOf.AddDays(-6), asOf.AddHours(1), 1),
            Ticket(3, 10, 7, 3, asOf, asOf.AddHours(-1), 2),
            Ticket(4, 10, 7, 3, asOf.AddDays(-1), asOf.AddDays(-1), null),
            Ticket(5, 10, 7, 3, asOf.AddDays(-4), asOf.AddDays(-2), 5));
        await db.SaveChangesAsync();

        var metrics = await new SatisfactionHistoricalMetricsProvider(db)
            .GetMetricsAsync(clientId: 10, agentId: 7, categorieId: 3, asOf, excludeTicketId: 5);

        Assert.Equal(1f, metrics.ClientNombreTicketsPrecedents);
        Assert.Equal(4f, metrics.ClientNoteMoyenne);
        Assert.Equal(1f, metrics.AgentNombreTicketsPrecedents);
        Assert.Equal(1f, metrics.CategorieNombreTicketsPrecedents);
    }

    [Fact]
    public async Task GetMetricsAsync_ReturnsUnavailableZeroFilledMetricsForColdStart()
    {
        await using var db = CreateContext();

        var metrics = await new SatisfactionHistoricalMetricsProvider(db)
            .GetMetricsAsync(clientId: 10, agentId: null, categorieId: 3, DateTime.UtcNow);

        Assert.Equal(SatisfactionHistoricalMetrics.Default, metrics);
    }

    [Fact]
    public async Task GetMetricsAsync_ReusesOneSnapshotForMultipleTicketsWithinScope()
    {
        var databaseName = Guid.NewGuid().ToString();
        await using var db = CreateContext(databaseName);
        var asOf = new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc);
        var historicalTicket = Ticket(1, 10, 7, 3, asOf.AddDays(-10), asOf.AddDays(-2), 5);
        db.Tickets.Add(historicalTicket);
        await db.SaveChangesAsync();

        var provider = new SatisfactionHistoricalMetricsProvider(db);
        var concurrentMetrics = await Task.WhenAll(
            Enumerable.Range(90, 8)
                .Select(ticketId => provider.GetMetricsAsync(10, 7, 3, asOf, excludeTicketId: ticketId)));
        var firstPredictionMetrics = concurrentMetrics[0];
        Assert.All(concurrentMetrics, metrics => Assert.Equal(firstPredictionMetrics, metrics));

        historicalTicket.Note = 2;
        await db.SaveChangesAsync();

        var secondPredictionMetrics = await provider.GetMetricsAsync(10, 7, 3, asOf, excludeTicketId: 91);
        await using var nextScopeDb = CreateContext(databaseName);
        var nextScopeMetrics = await new SatisfactionHistoricalMetricsProvider(nextScopeDb)
            .GetMetricsAsync(10, 7, 3, asOf, excludeTicketId: 91);

        Assert.Equal(5f, firstPredictionMetrics.ClientNoteMoyenne);
        Assert.Equal(firstPredictionMetrics, secondPredictionMetrics);
        Assert.Equal(2f, nextScopeMetrics.ClientNoteMoyenne);
    }

    [Fact]
    public async Task GetMetricsAsync_AppliesEachReferenceTimeToTheSharedSnapshot()
    {
        await using var db = CreateContext();
        var firstAsOf = new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc);
        db.Tickets.Add(Ticket(
            1,
            10,
            7,
            3,
            firstAsOf.AddDays(-2),
            firstAsOf.AddHours(1),
            4));
        await db.SaveChangesAsync();

        var provider = new SatisfactionHistoricalMetricsProvider(db);
        var beforeClosure = await provider.GetMetricsAsync(10, 7, 3, firstAsOf);
        var afterClosure = await provider.GetMetricsAsync(10, 7, 3, firstAsOf.AddHours(2));

        Assert.Equal(SatisfactionHistoricalMetrics.Default, beforeClosure);
        Assert.Equal(1f, afterClosure.ClientNombreTicketsPrecedents);
        Assert.Equal(4f, afterClosure.ClientNoteMoyenne);
        Assert.Equal(1f, afterClosure.AgentNombreTicketsPrecedents);
        Assert.Equal(1f, afterClosure.CategorieNombreTicketsPrecedents);
    }

    [Fact]
    public async Task GetMetricsAsync_DoesNotKeepCanceledSnapshotAndPropagatesLoadErrors()
    {
        await using var db = CreateContext();
        var asOf = new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc);
        db.Tickets.Add(Ticket(1, 10, 7, 3, asOf.AddDays(-2), asOf.AddDays(-1), 4));
        await db.SaveChangesAsync();

        var provider = new SatisfactionHistoricalMetricsProvider(db);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            provider.GetMetricsAsync(10, 7, 3, asOf, null, cancellation.Token));

        var retriedMetrics = await provider.GetMetricsAsync(10, 7, 3, asOf);
        Assert.Equal(4f, retriedMetrics.ClientNoteMoyenne);

        var disposedDb = CreateContext();
        var failingProvider = new SatisfactionHistoricalMetricsProvider(disposedDb);
        await disposedDb.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            failingProvider.GetMetricsAsync(10, 7, 3, asOf));
    }

    private static AppDbContext CreateContext(string? databaseName = null)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName ?? Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static Ticket Ticket(
        int id,
        int clientId,
        int? agentId,
        int categoryId,
        DateTime createdAt,
        DateTime? closedAt,
        int? note) =>
        new()
        {
            Id = id,
            ClientId = clientId,
            AgentPrincipalId = agentId,
            CategorieId = categoryId,
            Statut = TicketStatus.Clos,
            DateCreation = createdAt,
            DateFermeture = closedAt,
            Note = note
        };
}
