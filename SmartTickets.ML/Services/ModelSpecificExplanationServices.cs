using System;
using System.Collections.Generic;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Data.Models;

namespace SmartTickets.ML.Services
{
    public class SlaRiskExplanationService : PredictionExplanationServiceBase<SlaRiskData>
    {
        protected override bool IsFeatureAtypical(FeatureImportanceEntry feature, SlaRiskData features)
        {
            var maxHeures = features.MaxHeuresTraitementTicket;

            return feature.FeatureName switch
            {
                var name when name.Contains("MaxHeures", StringComparison.OrdinalIgnoreCase)
                    => features.MaxHeuresTraitementTicket < 8f,
                var name when name.Contains("Priorite", StringComparison.OrdinalIgnoreCase)
                    => features.Priorite >= 3f,
                _ => false,
            };
        }

        protected override IEnumerable<string> GetLocalExplanations(SlaRiskData features, float predictedValue, float referenceValue)
        {
            var explanations = new List<string>();

            if (predictedValue > 0.6f)
                explanations.Add($"Probabilite de depassement elevee ({predictedValue:P0})");

            var threshold = features.MaxHeuresTraitementTicket;
            var elapsedHours = Math.Max(0f, referenceValue);
            if (threshold > 0 && elapsedHours >= threshold)
                explanations.Add("Seuil SLA depasse");
            else if (threshold > 0 && threshold - elapsedHours <= threshold * 0.20f)
                explanations.Add("Ticket proche du seuil SLA");

            return explanations;
        }
    }

    public class SatisfactionExplanationService : PredictionExplanationServiceBase<SatisfactionData>
    {
        protected override bool IsFeatureAtypical(FeatureImportanceEntry feature, SatisfactionData features)
        {
            return feature.FeatureName switch
            {
                var name when name.Contains("AgentRating", StringComparison.OrdinalIgnoreCase)
                    => features.AgentRating < 2.5f,
                var name when name.Contains("CoutEstime", StringComparison.OrdinalIgnoreCase)
                    => features.CoutEstimeParMinute > 8f,
                _ => false,
            };
        }

        protected override IEnumerable<string> GetLocalExplanations(SatisfactionData features, float predictedValue, float referenceValue)
        {
            var explanations = new List<string>();

            if (features.AgentRating < 3f)
                explanations.Add("Rating de l'agent faible");

            if (features.CoutEstimeParMinute > 5f)
                explanations.Add("Cout eleve");

            return explanations;
        }
    }
}
