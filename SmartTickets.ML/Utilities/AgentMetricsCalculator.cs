using SmartTickets.ML.Interfaces;

namespace SmartTickets.ML.Utilities;

/// <summary>
/// Calcule les métriques comportementales d'un agent à un instant donné (point-in-time).
/// Partagé entre l'inférence (AgentMetricsProvider) et l'entraînement (TrainingDataProvider).
/// </summary>
public static class AgentMetricsCalculator
{
    /// <summary>
    /// Snapshot minimal d'un ticket pour le calcul point-in-time.
    /// </summary>
    public readonly record struct TicketSnapshot(
        int Id,
        DateTime DateCreation,
        DateTime? DateFermeture,
        double? DureeReelleMinutes);

    /// <summary>
    /// Calcule les métriques agent à la date <paramref name="asOf"/>.
    /// </summary>
    /// <param name="tickets">Tickets historiques associés à l'agent principal.</param>
    /// <param name="asOf">Date de référence (typiquement DateCreation du ticket évalué).</param>
    /// <param name="excludeTicketId">
    /// Ticket exclu du calcul de AvgResolutionMin (leave-one-out).
    /// N'affecte pas Velocity ni OpenTickets.
    /// </param>
    public static AgentMetrics Compute(
        IEnumerable<TicketSnapshot> tickets,
        DateTime asOf,
        int? excludeTicketId = null)
    {
        var fourWeeksAgo = asOf.AddDays(-28);
        var relevant = tickets
            .Where(t => t.DateCreation <= asOf)
            .OrderBy(t => t.Id)
            .ToList();

        if (relevant.Count == 0)
        {
            return AgentMetrics.Default;
        }

        var resolvedLast4Weeks = relevant.Count(t =>
            t.DateFermeture.HasValue
            && t.DateFermeture.Value >= fourWeeksAgo
            && t.DateFermeture.Value <= asOf);

        var openTickets = relevant.Count(t =>
            !t.DateFermeture.HasValue || t.DateFermeture.Value > asOf);

        var closedTickets = relevant.Count(t =>
            t.DateFermeture.HasValue && t.DateFermeture.Value <= asOf);

        var closedDurations = relevant
            .Where(t =>
                t.DateFermeture.HasValue
                && t.DateFermeture.Value <= asOf
                && t.DureeReelleMinutes > 0
                && (!excludeTicketId.HasValue || t.Id != excludeTicketId.Value))
            .Select(t => (float)t.DureeReelleMinutes!.Value)
            .ToList();

        var avgResolution = closedDurations.Count > 0
            ? closedDurations.Average()
            : 0f;

        return new AgentMetrics
        {
            Velocity = resolvedLast4Weeks / 4f,
            OpenTickets = openTickets,
            AvgResolutionMin = avgResolution,
            Experience = closedTickets
        };
    }
}
