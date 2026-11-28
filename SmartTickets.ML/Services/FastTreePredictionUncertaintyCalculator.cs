using System;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Caching;
using SmartTickets.ML.Data.Models;

namespace SmartTickets.ML.Services
{
    /// <summary>
    /// Estimation simple de l'incertitude pour les predictions de probabilite.
    /// Strategie:
    /// - Produit une plage indicative non calibree a partir de la taille d'evaluation.
    /// - Cette plage ne constitue ni un intervalle de confiance ni un intervalle de prediction.
    ///
    /// Remarque: Il s'agit d'une estimation rapide et conservatrice. Une implementation plus precise
    /// (variance des sorties des arbres FastTree ou bootstrap) peut etre ajoutee si on peut acceder
    /// aux internals du modele charge.
    /// </summary>
    public class FastTreePredictionUncertaintyCalculator : IPredictionUncertaintyCalculator
    {
        private readonly IModelProvider _modelProvider;

        public FastTreePredictionUncertaintyCalculator(IModelProvider modelProvider)
        {
            _modelProvider = modelProvider ?? throw new ArgumentNullException(nameof(modelProvider));
        }

        public PredictionInterval CalculateProbabilityInterval(string modelName, float probability)
        {
            var metadata = _modelProvider.GetMetadata(modelName);
            return metadata is null
                ? CalculateProbabilityInterval(probability, null)
                : CalculateProbabilityInterval(probability, metadata);
        }

        public PredictionInterval CalculateProbabilityInterval(float probability, ModelMetadata? metadata)
        {
            var p = Math.Clamp(probability, 0f, 1f);
            // The current supervised protocol is Validation-based for development evaluation.
            // Legacy TestSamples is never treated as authoritative validation provenance.
            long n = 0;
            if (metadata?.Report?.ValidationSamples > 0)
                n = metadata.Report.ValidationSamples;
            else if (metadata?.Report?.TrainSamples > 0)
                n = metadata.Report.TrainSamples;

            if (n <= 0)
            {
                // Safe, non-authoritative fallback: the calculation remains usable without
                // silently inventing Validation/Test semantics from legacy fields.
                n = 100;
            }

            // variance of a binomial proportion: p*(1-p)/n
            var variance = (double)p * (1.0 - p) / n;
            var se = Math.Sqrt(variance);

            // This heuristic has no statistical coverage guarantee.
            const double z = 1.96;
            var lower = p - (float)(z * se);
            var upper = p + (float)(z * se);

            // clamp
            lower = Math.Clamp(lower, 0f, 1f);
            upper = Math.Clamp(upper, 0f, 1f);

            return new PredictionInterval(lower, upper);
        }
    }
}
