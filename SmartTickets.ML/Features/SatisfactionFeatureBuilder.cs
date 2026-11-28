using SmartTickets.Core.Entities;
using SmartTickets.ML.Data.Models;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Utilities;

namespace SmartTickets.ML.Features
{
    public class SatisfactionFeatureBuilder : IFeatureBuilder<SatisfactionData, SatisfactionFeatureContext>
    {
        public SatisfactionData BuildFrom(Ticket ticket, SatisfactionFeatureContext context)
        {
            var am = context.AgentMetrics;
            var historical = context.HistoricalMetrics ?? SatisfactionHistoricalMetrics.Default;
            var dureeEstimee = (float)(ticket.Intervention?.DureeEstimeeMinutes ?? 0);
            var coutHoraire = (float)(double)(ticket.AgentPrincipal?.CoutHoraire ?? 0);
            var coutEstime = dureeEstimee * (coutHoraire / 60f);

            return new SatisfactionData
            {
                CategorieId = ticket.CategorieId,
                Priorite = (float)ticket.Priorite,
                CompanyId = ticket.ClientId,
                InterventionId = ticket.InterventionId ?? 0,
                AgentVelocity = am.Velocity,
                // Stabilize long-tailed agent metrics using log1p transform to reduce influence of outliers
                AgentOpenTickets = FeatureCalculator.TransformLongTail(am.OpenTickets),
                AgentAvgResolutionMin = FeatureCalculator.TransformLongTail(am.AvgResolutionMin),
                AgentRating = (float)(double)(ticket.AgentPrincipal?.Rating ?? 0),
                AgentTypeEncoded = ticket.AgentPrincipal?.AgentType ?? string.Empty,
                // Collaborators normalization already caps at 10
                NbCollaborateurs = FeatureCalculator.NormalizeCollaborateurs(ticket.Collaborateurs?.Count ?? 0),
                // Winsorize then stabilize heavy-tailed monetary/duration features
                CoutEstime = FeatureCalculator.TransformLongTail(FeatureCalculator.TransformWinsorize(coutEstime, 100000f)),
                CoutEstimeParMinute = FeatureCalculator.TransformLongTail(FeatureCalculator.TransformWinsorize(FeatureCalculator.CoutParMinute(coutEstime, dureeEstimee), 1000f)),
                DureeEstimeeMinutes = FeatureCalculator.TransformLongTail(FeatureCalculator.TransformWinsorize(dureeEstimee, 10000f)),
                PrixForfaitaire = (float)(double)(ticket.Intervention?.PrixForfaitaire ?? 0),
                SecteurEntreprise = ticket.Client?.Secteur ?? string.Empty,
                ClientNombreTicketsPrecedents = historical.ClientNombreTicketsPrecedents,
                ClientHistoriqueNoteMoyenne = historical.ClientNoteMoyenne,
                ClientHistoriqueDisponible = historical.ClientHistoriqueDisponible,
                AgentNombreTicketsPrecedents = historical.AgentNombreTicketsPrecedents,
                AgentHistoriqueNoteMoyenne = historical.AgentNoteMoyenne,
                AgentHistoriqueDisponible = historical.AgentHistoriqueDisponible,
                CategorieNombreTicketsPrecedents = historical.CategorieNombreTicketsPrecedents,
                CategorieHistoriqueNoteMoyenne = historical.CategorieNoteMoyenne,
                CategorieHistoriqueDisponible = historical.CategorieHistoriqueDisponible,
                SampleWeight = 1f,
                DateCreation = ticket.DateCreation
            };
        }
    }
}
