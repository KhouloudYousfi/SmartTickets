using SmartTickets.Core.Entities;
using SmartTickets.ML.DTOs;

namespace SmartTickets.ML.Interfaces;

/// <summary>
/// Contrat du service de prediction de la satisfaction client.
/// </summary>
public interface ISatisfactionPredictionService
{
    /// <summary>
    /// Predire le niveau de satisfaction associe a un ticket.
    /// </summary>
    /// <param name="ticket">Ticket a analyser.</param>
    /// <returns>Resultat de la prediction.</returns>
    Task<SatisfactionPredictionResponse> PredictAsync(Ticket ticket);

    Task<SatisfactionPredictionResponse> PredictAtAsync(Ticket ticket, DateTime asOfUtc)
        => PredictAsync(ticket);

    Task<SatisfactionPredictionResponse> PredictAtAsync(
        Ticket ticket,
        DateTime asOfUtc,
        CancellationToken cancellationToken) =>
        PredictAtAsync(ticket, asOfUtc);
}