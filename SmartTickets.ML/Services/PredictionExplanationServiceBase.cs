using System;
using System.Collections.Generic;
using System.Linq;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Interfaces;

namespace SmartTickets.ML.Services
{
    public abstract class PredictionExplanationServiceBase<TInput> : IPredictionExplanationService<TInput>
    {
        public IReadOnlyList<string> Explain(
            TInput features,
            IEnumerable<FeatureImportanceEntry>? topFeatures,
            float predictedValue,
            float referenceValue)
        {
            ArgumentNullException.ThrowIfNull(features);

            var explanations = new List<string>();

            if (topFeatures is { } featuresList && featuresList.Any())
            {
                foreach (var feature in featuresList.Take(5))
                {
                    if (IsFeatureAtypical(feature, features))
                    {
                        explanations.Add($"[Modele] {feature.FeatureName} (importance globale : {feature.ImportanceScore:F3})");
                    }
                }
            }

            foreach (var explanation in GetLocalExplanations(features, predictedValue, referenceValue))
            {
                if (!string.IsNullOrWhiteSpace(explanation))
                {
                    explanations.Add(explanation);
                }
            }

            if (explanations.Count == 0)
            {
                explanations.Add("Facteurs dans les normes.");
            }

            return explanations;
        }

        protected abstract bool IsFeatureAtypical(FeatureImportanceEntry feature, TInput features);

        protected abstract IEnumerable<string> GetLocalExplanations(TInput features, float predictedValue, float referenceValue);
    }
}
