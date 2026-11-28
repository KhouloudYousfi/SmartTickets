using Microsoft.ML;
using SmartTickets.ML.Training.Pipelines;
using SmartTickets.ML.Training;

namespace SmartTickets.ML.Hosting;

/// <summary>
/// Contrat de chargement des donnees d'entrainement pour les modeles ML actifs.
/// Doit etre implemente par l'application consommatrice (projet Infrastructure ou API)
/// car seule celle-ci connait le DbContext et la logique de requete EF Core.
///
/// L'implementation attendue charge uniquement les pipelines actifs SlaRisk et Satisfaction.
/// Les modeles retirees ne doivent pas etre references dans le runtime final.
/// </summary>
public interface ITrainingDataProvider
{
    async Task<TrainingDataset> LoadTrainingDatasetAsync(
        ITrainingPipeline pipeline,
        MLContext mlContext,
        CancellationToken cancellationToken)
    {
        var data = await LoadTrainingDataAsync(pipeline, mlContext, cancellationToken).ConfigureAwait(false);
        return new TrainingDataset(
            data,
            TrainingDatasetProvenance.FromDataView(
                data,
                pipeline.ModelName,
                "FeatureSchema:" + pipeline.InputType.FullName,
                "ProviderLabels"));
    }

    /// <summary>
    /// Charge les donnees d'entrainement pour un pipeline donne.
    /// </summary>
    /// <param name="pipeline">Pipeline cible (informations sur le modele et le type de donnees attendu).</param>
    /// <param name="mlContext">Contexte ML.NET pour creer le IDataView.</param>
    /// <param name="cancellationToken">Token d'annulation asynchrone.</param>
    /// <returns>IDataView pret a etre passe au TrainerService.</returns>
    Task<IDataView> LoadTrainingDataAsync(
        ITrainingPipeline pipeline,
        MLContext mlContext,
        CancellationToken cancellationToken);
}

public sealed record TrainingDataset(IDataView Data, TrainingDatasetProvenance Provenance);
