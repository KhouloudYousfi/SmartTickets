using SmartTickets.ML.Configuration;
using SmartTickets.ML.Data.Models;
using SmartTickets.ML.DTOs;

namespace SmartTickets.ML.Interfaces
{
    /// <summary>
    /// Niveaux de confiance pour les prédictions ML.
    /// </summary>
    public enum PredictionConfidence
    {
        Faible,
        Moyenne,
        Elevee
    }

    /// <summary>
    /// Plage indicative non calibree autour d'un score de classification binaire,
    /// sans garantie de couverture statistique.
    /// </summary>
    public sealed record PredictionInterval(float Min, float Max);

    /// <summary>
    /// Calculateur d'incertitude pour les predictions de probabilite (classification binaire).
    /// Retourne une plage indicative non calibree (Min/Max), sans garantie de couverture.
    /// </summary>
    public interface IPredictionUncertaintyCalculator
    {
        PredictionInterval CalculateProbabilityInterval(string modelName, float probability);

        PredictionInterval CalculateProbabilityInterval(float probability, ModelMetadata? metadata);
    }

    /// <summary>
    /// Service d'explication locale pour les predictions.
    /// </summary>
    /// <typeparam name="TInput">Type de donnees de features.</typeparam>
    public interface IPredictionExplanationService<TInput>
    {
        IReadOnlyList<string> Explain(TInput features, IEnumerable<FeatureImportanceEntry>? topFeatures, float predictedValue, float referenceValue);
    }
}
