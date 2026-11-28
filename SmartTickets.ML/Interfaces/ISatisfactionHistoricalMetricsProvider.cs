namespace SmartTickets.ML.Interfaces;

/// <summary>
/// Fournit des statistiques historiques point-in-time (client, agent, categorie)
/// utilisees comme features du modele Satisfaction.
///
/// Regle stricte respectee par toute implementation :
///     H.DateCreation &lt; T.DateCreation   ET   H.Id != T.Id
///
/// Aucune ligne posterieure ou egale a la date de reference n'est utilisee, et le
/// ticket courant est toujours exclu explicitement (parametre excludeTicketId).
/// </summary>
public interface ISatisfactionHistoricalMetricsProvider
{
    /// <summary>
    /// Calcule les agregats historiques (nombre de tickets notes anterieurs,
    /// note moyenne, disponibilite) pour le client, l'agent principal et la
    /// categorie du ticket, a la date de reference <paramref name="asOf"/>.
    /// </summary>
    /// <param name="clientId">Identifiant du client (Ticket.ClientId).</param>
    /// <param name="agentId">Identifiant de l'agent principal, si assigne.</param>
    /// <param name="categorieId">Identifiant de la categorie du ticket.</param>
    /// <param name="asOf">Date de reference (typiquement Ticket.DateCreation).</param>
    /// <param name="excludeTicketId">Ticket courant a exclure explicitement de l'historique.</param>
    Task<SatisfactionHistoricalMetrics> GetMetricsAsync(
        int clientId,
        int? agentId,
        int categorieId,
        DateTime asOf,
        int? excludeTicketId = null);

    Task<SatisfactionHistoricalMetrics> GetMetricsAsync(
        int clientId,
        int? agentId,
        int categorieId,
        DateTime asOf,
        int? excludeTicketId,
        CancellationToken cancellationToken) =>
        GetMetricsAsync(clientId, agentId, categorieId, asOf, excludeTicketId);
}

/// <summary>
/// Agregats historiques point-in-time utilises comme features du modele Satisfaction.
///
/// Chaque bloc (Client/Agent/Categorie) est accompagne d'un flag de disponibilite
/// explicite plutot que d'un simple zero-fill : en cold-start (aucun historique
/// anterieur), la moyenne vaut 0 ET le flag "Disponible" vaut 0, ce qui permet au
/// modele de distinguer "pas d'historique" de "historique avec une mauvaise moyenne"
/// (voir Diagnostics/satisfaction_correction.md, regle 9).
/// </summary>
public sealed record SatisfactionHistoricalMetrics
{
    public float ClientNombreTicketsPrecedents { get; init; }
    public float ClientNoteMoyenne { get; init; }
    public float ClientHistoriqueDisponible { get; init; }

    public float AgentNombreTicketsPrecedents { get; init; }
    public float AgentNoteMoyenne { get; init; }
    public float AgentHistoriqueDisponible { get; init; }

    public float CategorieNombreTicketsPrecedents { get; init; }
    public float CategorieNoteMoyenne { get; init; }
    public float CategorieHistoriqueDisponible { get; init; }

    public static readonly SatisfactionHistoricalMetrics Default = new();
}
