using Microsoft.EntityFrameworkCore;
using SmartTickets.Infrastructure.Data;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Utilities;

namespace SmartTickets.Infrastructure.ML;

/// <summary>
/// Implémentation du fournisseur de métriques comportementales d'agent via Entity Framework.
/// Les métriques sont calculées point-in-time à la date <paramref name="asOf"/>.
/// </summary>
public class AgentMetricsProvider : IAgentMetricsProvider
{
    private readonly AppDbContext _dbContext;
    private readonly object _cacheLock = new();
    private Task<Dictionary<int, List<AgentMetricsCalculator.TicketSnapshot>>>? _ticketsTask;

    public AgentMetricsProvider(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<AgentMetrics> GetMetricsAsync(
        int? agentId,
        DateTime asOf,
        int? excludeTicketId = null)
        => await GetMetricsAsync(agentId, asOf, excludeTicketId, CancellationToken.None)
            .ConfigureAwait(false);

    public async Task<AgentMetrics> GetMetricsAsync(
        int? agentId,
        DateTime asOf,
        int? excludeTicketId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!agentId.HasValue)
        {
            return AgentMetrics.Default;
        }

        Task<Dictionary<int, List<AgentMetricsCalculator.TicketSnapshot>>> ticketsTask;
        lock (_cacheLock)
        {
            _ticketsTask ??= LoadTicketsAsync(cancellationToken);
            ticketsTask = _ticketsTask;
        }

        Dictionary<int, List<AgentMetricsCalculator.TicketSnapshot>> ticketsByAgent;
        try
        {
            ticketsByAgent = await ticketsTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            lock (_cacheLock)
            {
                if (ReferenceEquals(_ticketsTask, ticketsTask))
                    _ticketsTask = null;
            }

            throw;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var tickets = ticketsByAgent.TryGetValue(agentId.Value, out var agentTickets)
            ? agentTickets
            : Enumerable.Empty<AgentMetricsCalculator.TicketSnapshot>();

        return AgentMetricsCalculator.Compute(tickets, asOf, excludeTicketId);
    }

    private async Task<Dictionary<int, List<AgentMetricsCalculator.TicketSnapshot>>> LoadTicketsAsync(
        CancellationToken cancellationToken)
    {
        var rows = await _dbContext.Tickets
            .AsNoTracking()
            .Where(t => t.AgentPrincipalId != null)
            .OrderBy(t => t.AgentPrincipalId)
            .ThenBy(t => t.Id)
            .Select(t => new AgentSnapshotRow(
                t.AgentPrincipalId!.Value,
                new AgentMetricsCalculator.TicketSnapshot(
                    t.Id,
                    t.DateCreation,
                    t.DateFermeture,
                    t.DureeReelleMinutes)))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows
            .GroupBy(row => row.AgentId)
            .ToDictionary(
                group => group.Key,
                group => group.Select(row => row.Snapshot).OrderBy(snapshot => snapshot.Id).ToList());
    }

    private sealed record AgentSnapshotRow(
        int AgentId,
        AgentMetricsCalculator.TicketSnapshot Snapshot);
}
