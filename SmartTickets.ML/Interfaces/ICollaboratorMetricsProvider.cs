namespace SmartTickets.ML.Interfaces;

/// <summary>
/// Fournit des métriques agrégées calculées sur un ensemble de collaborateurs.
/// </summary>
public interface ICollaboratorMetricsProvider
{
    /// <summary>
    /// Retourne les métriques agrégées pour les collaborateurs fournis à l'AsOf obligatoire.
    /// </summary>
    Task<CollaboratorMetrics> GetMetricsAsync(IEnumerable<int> agentIds, DateTime asOf);

    Task<CollaboratorMetrics> GetMetricsAsync(
        IEnumerable<int> agentIds,
        DateTime asOf,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return GetMetricsAsync(agentIds, asOf);
    }
}

/// <summary>
/// Métriques comportementales et métier agrégées d'un groupe de collaborateurs.
/// </summary>
public record CollaboratorMetrics
{
    public float Velocity { get; init; }
    public float AvgResolutionMin { get; init; }
    public float OpenTickets { get; init; }
    public float Experience { get; init; }
    public float TempsPasseMoyen { get; init; }
    public float CoutHoraireMoyen { get; init; }
    public float RatingMoyen { get; init; }
    public float SeniorRatio { get; init; }

    public static readonly CollaboratorMetrics Default = new()
    {
        Velocity = 0f,
        AvgResolutionMin = 0f,
        OpenTickets = 0f,
        Experience = 0f,
        TempsPasseMoyen = 0f,
        CoutHoraireMoyen = 0f,
        RatingMoyen = 0f,
        SeniorRatio = 0f
    };
}
