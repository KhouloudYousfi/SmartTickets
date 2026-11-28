using Microsoft.EntityFrameworkCore;
using SmartTickets.Infrastructure.Data;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Utilities;

namespace SmartTickets.Infrastructure.ML;

/// <summary>
/// Implémentation EF Core des métriques agrégées de collaborateurs.
/// Les métriques sont calculées point-in-time à la date <paramref name="asOf"/>.
/// </summary>
public class CollaboratorMetricsProvider : ICollaboratorMetricsProvider
{
    private readonly AppDbContext _dbContext;
    private readonly object _cacheLock = new();
    private Task<MetricsCache>? _cacheTask;

    public CollaboratorMetricsProvider(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<CollaboratorMetrics> GetMetricsAsync(IEnumerable<int> agentIds, DateTime asOf)
        => await GetMetricsAsync(agentIds, asOf, CancellationToken.None).ConfigureAwait(false);

    public async Task<CollaboratorMetrics> GetMetricsAsync(
        IEnumerable<int> agentIds,
        DateTime asOf,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var ids = agentIds?
            .Where(id => id > 0)
            .Distinct()
            .OrderBy(id => id)
            .ToList() ?? [];

        if (ids.Count == 0)
        {
            return CollaboratorMetrics.Default;
        }

        Task<MetricsCache> cacheTask;
        lock (_cacheLock)
        {
            _cacheTask ??= LoadCacheAsync(cancellationToken);
            cacheTask = _cacheTask;
        }

        MetricsCache cache;
        try
        {
            cache = await cacheTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            lock (_cacheLock)
            {
                if (ReferenceEquals(_cacheTask, cacheTask))
                    _cacheTask = null;
            }

            throw;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var agentLookup = new Dictionary<int, List<AgentMetricsCalculator.TicketSnapshot>>();
        foreach (var agentId in ids)
        {
            if (cache.TicketsByAgent.TryGetValue(agentId, out var snapshots))
            {
                agentLookup[agentId] = snapshots;
            }
        }

        var agentProfiles = ids
            .Where(id => cache.AgentsById.TryGetValue(id, out _))
            .Select(id => cache.AgentsById[id])
            .ToList();

        var perAgentMetrics = new List<AgentMetrics>();
        foreach (var agentId in ids)
        {
            if (!agentLookup.TryGetValue(agentId, out var snapshots))
            {
                perAgentMetrics.Add(AgentMetrics.Default);
                continue;
            }

            perAgentMetrics.Add(AgentMetricsCalculator.Compute(snapshots, asOf));
        }

        var averageVelocity = perAgentMetrics.Average(m => m.Velocity);
        var averageResolution = perAgentMetrics.Average(m => m.AvgResolutionMin);
        var averageOpenTickets = perAgentMetrics.Average(m => m.OpenTickets);
        var averageExperience = perAgentMetrics.Average(m => m.Experience);

        var averageCoutHoraire = agentProfiles.Count == 0
            ? 0f
            : agentProfiles.Average(p => (float)p.CoutHoraire);

        var averageRating = agentProfiles.Count == 0
            ? 0f
            : agentProfiles.Average(p => p.Rating.HasValue ? (float)p.Rating.Value : 0f);

        var seniorRatio = agentProfiles.Count == 0
            ? 0f
            : agentProfiles.Count(p => IsSenior(p.AgentType)) / (float)agentProfiles.Count;

        return new CollaboratorMetrics
        {
            Velocity = averageVelocity,
            AvgResolutionMin = averageResolution,
            OpenTickets = averageOpenTickets,
            Experience = averageExperience,
            TempsPasseMoyen = 0f,
            CoutHoraireMoyen = averageCoutHoraire,
            RatingMoyen = averageRating,
            SeniorRatio = seniorRatio
        };
    }

    private static bool IsSenior(string? agentType)
        => !string.IsNullOrWhiteSpace(agentType)
           && agentType.Contains("senior", StringComparison.OrdinalIgnoreCase);

    private sealed record AgentSnapshotRow(
        int AgentId,
        AgentMetricsCalculator.TicketSnapshot Snapshot);

    private sealed record AgentProfileRow(
        int Id,
        string? AgentType,
        decimal CoutHoraire,
        decimal? Rating);

    private sealed record MetricsCache(
        Dictionary<int, List<AgentMetricsCalculator.TicketSnapshot>> TicketsByAgent,
        Dictionary<int, AgentProfileRow> AgentsById);

    private async Task<MetricsCache> LoadCacheAsync(CancellationToken cancellationToken)
    {
        var tickets = await _dbContext.Tickets
            .AsNoTracking()
            .Where(t => t.AgentPrincipalId != null)
            .OrderBy(t => t.AgentPrincipalId)
            .ThenBy(t => t.Id)
            .Select(t => new AgentSnapshotRow(
                t.AgentPrincipalId!.Value,
                new AgentMetricsCalculator.TicketSnapshot(t.Id, t.DateCreation, t.DateFermeture, t.DureeReelleMinutes)))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var agents = await _dbContext.Agents
            .AsNoTracking()
            .OrderBy(agent => agent.Id)
            .Select(a => new AgentProfileRow(a.Id, a.AgentType, a.CoutHoraire, a.Rating))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return new MetricsCache(
            tickets.GroupBy(row => row.AgentId)
                .ToDictionary(
                    group => group.Key,
                    group => group.Select(row => row.Snapshot).OrderBy(snapshot => snapshot.Id).ToList()),
            agents.ToDictionary(agent => agent.Id));
    }
}
