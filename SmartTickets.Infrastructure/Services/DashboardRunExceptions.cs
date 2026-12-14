namespace SmartTickets.Infrastructure.Services;

public sealed class DashboardRunUnavailableException : InvalidOperationException
{
    public DashboardRunUnavailableException(string runId)
        : base($"Le contexte de dashboard '{runId}' a expiré, n'existe plus ou ne correspond pas à la requête.")
    {
        RunId = runId;
    }

    public string RunId { get; }
}

public sealed class SlaDashboardModelGenerationChangedException : InvalidOperationException
{
    public SlaDashboardModelGenerationChangedException(IEnumerable<string> generationIds)
        : base("La génération du modèle SLA a changé pendant la création du snapshot.")
    {
        GenerationIds = generationIds.OrderBy(value => value, StringComparer.Ordinal).ToArray();
    }

    public IReadOnlyList<string> GenerationIds { get; }
}
