using SmartTickets.Core.Entities;
using SmartTickets.ML.DTOs;
using SmartTickets.ML.Ranking.DTOs;

namespace SmartTickets.ML.Ranking.Services;

/// <summary>
/// Contrat du service d'orchestration du classement TOPSIS.
/// Ce service est responsable de la récupération des prédictions ML,
/// de la construction des vecteurs de critères, de l'exécution du
/// moteur de classement et de la préparation de la réponse explicable.
/// </summary>
public interface ITopsisRankingService
{
    /// <summary>
    /// Classe un ensemble de tickets ouverts selon la méthode TOPSIS.
    /// </summary>
    /// <param name="tickets">Tickets ouverts à classer.</param>
    /// <returns>Liste ordonnée des tickets classés avec explication.</returns>
    Task<IReadOnlyList<RankingResponse>> RankAsync(IReadOnlyCollection<Ticket> tickets);

    /// <summary>
    /// Classe un ensemble de tickets ouverts selon la méthode TOPSIS,
    /// avec une limite sur le nombre de résultats retournés.
    /// </summary>
    /// <param name="tickets">Tickets ouverts à classer.</param>
    /// <param name="topN">Nombre maximum de résultats à retourner.</param>
    /// <returns>Liste ordonnée des tickets classés avec explication.</returns>
    Task<IReadOnlyList<RankingResponse>> RankAsync(
        IReadOnlyCollection<Ticket> tickets,
        int topN);

    /// <summary>
    /// Classe un ensemble de tickets à un instant de référence explicite.
    /// </summary>
    /// <param name="tickets">Tickets ouverts à classer.</param>
    /// <param name="topN">Nombre maximum de résultats à retourner.</param>
    /// <param name="asOf">Instant unique utilisé pour les calculs temporels.</param>
    Task<IReadOnlyList<RankingResponse>> RankAsync(
        IReadOnlyCollection<Ticket> tickets,
        int topN,
        DateTime asOf);

    Task<IReadOnlyList<RankingResponse>> RankAsync(
        IReadOnlyCollection<Ticket> tickets,
        int topN,
        DateTime asOf,
        CancellationToken cancellationToken) =>
        RankAsync(tickets, topN, asOf);

    /// <summary>
    /// Classe les tickets à partir de prédictions déjà calculées.
    /// Ce chemin ne déclenche aucune nouvelle prédiction ML.
    /// </summary>
    Task<IReadOnlyList<RankingResponse>> RankAsync(
        IReadOnlyCollection<Ticket> tickets,
        IReadOnlyCollection<PredictiveTicketSnapshot> snapshots,
        int topN,
        DateTime asOf);

    Task<RankingSummaryResponse> RankWithSummaryAsync(
        IReadOnlyCollection<Ticket> tickets,
        IReadOnlyCollection<PredictiveTicketSnapshot> snapshots,
        int topN,
        DateTime asOf,
        CancellationToken cancellationToken);

    Task<RankingSummaryResponse> RankWithSummaryAsync(
        IReadOnlyCollection<Ticket> tickets,
        int topN,
        DateTime asOf);

    Task<RankingSummaryResponse> RankWithSummaryAsync(
        IReadOnlyCollection<Ticket> tickets,
        int topN,
        DateTime asOf,
        CancellationToken cancellationToken) =>
        RankWithSummaryAsync(tickets, topN, asOf);

    Task<RankingDiagnosticSnapshot> RankDiagnosticAsync(
        IReadOnlyCollection<Ticket> tickets,
        DateTime asOf);

    Task<RankingDiagnosticSnapshot> RankDiagnosticAsync(
        IReadOnlyCollection<Ticket> tickets,
        DateTime asOf,
        CancellationToken cancellationToken) =>
        RankDiagnosticAsync(tickets, asOf);
}
