using SmartTickets.Core.Entities;
using SmartTickets.ML.Data.Models;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Training;
using SmartTickets.ML.Utilities;

namespace SmartTickets.ML.Features
{
    public class SlaRiskFeatureBuilder : IFeatureBuilder<SlaRiskData, SlaRiskFeatureContext>
    {
        public SlaRiskData BuildFrom(Ticket ticket, SlaRiskFeatureContext context)
        {
            var am = context.AgentMetrics;
            var collaboratorMetrics = context.CollaboratorMetrics ?? CollaboratorMetrics.Default;
            var asOf = context.AsOf;
            var slaThreshold = GetRequiredSlaThreshold(ticket);
            var temporalFeatures = FeatureCalculator.GetSlaRiskTemporalFeatures(
                ticket.DateCreation,
                asOf,
                slaThreshold);

            return new SlaRiskData
            {
                CategorieId = ticket.CategorieId,
                Priorite = (float)ticket.Priorite,
                CompanyId = ticket.ClientId,
                InterventionId = ticket.InterventionId ?? 0,
                JourSemaineSin = FeatureCalculator.GetJourSemaineSin(ticket.DateCreation),
                JourSemaineCos = FeatureCalculator.GetJourSemaineCos(ticket.DateCreation),
                MoisSin = FeatureCalculator.GetMoisSin(ticket.DateCreation),
                MoisCos = FeatureCalculator.GetMoisCos(ticket.DateCreation),
                HeureSin = FeatureCalculator.GetHeureSin(ticket.DateCreation),
                HeureCos = FeatureCalculator.GetHeureCos(ticket.DateCreation),
                AgentVelocity = am.Velocity,
                AgentOpenTickets = am.OpenTickets,
                AgentAvgResolutionMin = am.AvgResolutionMin,
                AgentExperience = am.Experience,
                AgentType = ticket.AgentPrincipal?.AgentType ?? string.Empty,
                AgentRating = (float)(ticket.AgentPrincipal?.Rating ?? 0m),
                CollaborateursVelocity = collaboratorMetrics.Velocity,
                CollaborateursAvgResolutionMin = collaboratorMetrics.AvgResolutionMin,
                CollaborateursOpenTickets = collaboratorMetrics.OpenTickets,
                CollaborateursExperience = collaboratorMetrics.Experience,
                CollaborateursTempsPasseMoyen = collaboratorMetrics.TempsPasseMoyen,
                CollaborateursCoutHoraireMoyen = collaboratorMetrics.CoutHoraireMoyen,
                CollaborateursRatingMoyen = collaboratorMetrics.RatingMoyen,
                CollaborateursSeniorRatio = collaboratorMetrics.SeniorRatio,
                NbCollaborateurs = FeatureCalculator.NormalizeCollaborateurs(ticket.Collaborateurs?.Count ?? 0),
                DureeEstimeeMinutes = (float)(ticket.Intervention?.DureeEstimeeMinutes ?? 0),
                CoutHoraireAgent = (float)(double)(ticket.AgentPrincipal?.CoutHoraire ?? 0),
                PrixForfaitaire = (float)(double)(ticket.Intervention?.PrixForfaitaire ?? 0),
                SecteurEntreprise = ticket.Client?.Secteur ?? string.Empty,
                MaxHeuresTraitementTicket = (float)(double)slaThreshold,
                DateCreation = ticket.DateCreation,
                AsOf = asOf,
                AgeMinutes = temporalFeatures.AgeMinutes,
                ElapsedSlaRatio = temporalFeatures.ElapsedSlaRatio,
                RemainingSlaMinutes = temporalFeatures.RemainingSlaMinutes,
                ObservationType = SlaRiskDatasetContract.ObservationType
            };
        }

        private static decimal GetRequiredSlaThreshold(Ticket ticket)
        {
            if (ticket.Client?.MaxHeuresTraitementTicket is not decimal threshold)
            {
                throw new InvalidOperationException(
                    $"SlaRisk requires a historically available MaxHeuresTraitementTicket for ticket {ticket.Id}.");
            }

            return threshold;
        }
    }
}
