using System;
using System.Linq;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.ML.Exceptions;

namespace SmartTickets.ML.Utilities;

/// <summary>
/// Helpers de requêtage partagé pour les modèles ML.
/// </summary>
public static class TicketQueryExtensions
{
    public static IQueryable<Ticket> WhereFermes(this IQueryable<Ticket> tickets)
        => tickets.Where(t => t.Statut == TicketStatus.Clos && t.DureeReelleMinutes > 0);

    public static void EnsureOpenTicketProductionEligibility(
        this Ticket ticket,
        string modelName,
        DateTime? asOfUtc = null)
    {
        ArgumentNullException.ThrowIfNull(ticket);

        if (ticket.Statut != TicketStatus.Ouvert)
        {
            throw new PredictionNotApplicableException(
                $"Predictions are available only for Open tickets (StatutId=4). Model '{modelName}' is not applicable for ticket {ticket.Id} with status {ticket.Statut}.");
        }

        if (asOfUtc is DateTime asOf
            && ticket.DateCreation > asOf)
        {
            throw new PredictionNotApplicableException(
                $"Predictions are not available before ticket creation. Model '{modelName}' is not applicable for ticket {ticket.Id} at {asOf:O}.");
        }
    }
}