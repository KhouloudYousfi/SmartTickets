namespace SmartTickets.ML.Interfaces;

/// <summary>
/// Fournit des métriques comportementales pré-calculées pour un agent.
/// Utilisé par les services de prédiction pour remplacer l'AgentId brut
/// par des features non-identifiantes (vélocité, charge, temps moyen).
/// </summary>
public interface IAgentMetricsProvider
{
    /// <summary>
    /// Retourne les métriques comportementales pour l'agent spécifié au AsOf explicite.
    /// Si l'agent n'existe pas, retourne des valeurs par défaut (0).
    /// </summary>
    Task<AgentMetrics> GetMetricsAsync(int? agentId, DateTime asOf, int? excludeTicketId = null);

    Task<AgentMetrics> GetMetricsAsync(
        int? agentId,
        DateTime asOf,
        int? excludeTicketId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return GetMetricsAsync(agentId, asOf, excludeTicketId);
    }
}

/// <summary>
/// Métriques comportementales pré-calculées d'un agent.
/// </summary>
public record AgentMetrics
{
    /// <summary>Tickets résolus par semaine (moyenne sur les 4 dernières semaines).</summary>
    public float Velocity { get; init; }

    /// <summary>Nombre de tickets actuellement ouverts pour cet agent.</summary>
    public float OpenTickets { get; init; }

    /// <summary>Temps de résolution moyen (minutes) sur les tickets clos.</summary>
    public float AvgResolutionMin { get; init; }

    /// <summary>Nombre total de tickets clôturés à la date de référence.</summary>
    public float Experience { get; init; }

    public static readonly AgentMetrics Default = new()
    {
        Velocity = 0f,
        OpenTickets = 0f,
        AvgResolutionMin = 0f,
        Experience = 0f
    };
}
