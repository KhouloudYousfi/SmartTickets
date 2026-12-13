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
