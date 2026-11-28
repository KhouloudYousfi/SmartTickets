using SmartTickets.Core.Entities;
using SmartTickets.ML.DTOs;

namespace SmartTickets.ML.Interfaces;

/// <summary>
/// Contrat du service de prediction du risque de depassement SLA.
/// Modele 100% autonome — aucune dependance envers Resolution ou Anomaly.
/// </summary>
public interface ISlaPredictionService
{
    /// <summary>
    /// Predire le risque de depassement SLA pour un ticket.
    /// </summary>
    /// <param name="ticket">Ticket a analyser. Ses navigation properties doivent etre chargees
    /// (Client, AgentPrincipal, Intervention, Collaborateurs).</param>
    /// <returns>Resultat de la prediction.</returns>
    Task<SlaPredictionResponse> PredictAsync(Ticket ticket);

    Task<SlaPredictionResponse> PredictAtAsync(Ticket ticket, DateTime asOfUtc)
        => PredictAsync(ticket);

    Task<SlaPredictionResponse> PredictAtAsync(
        Ticket ticket,
        DateTime asOfUtc,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return PredictAtAsync(ticket, asOfUtc);
    }
}