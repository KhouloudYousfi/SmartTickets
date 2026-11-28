using Microsoft.ML;
using SmartTickets.ML.Training.Evaluation;
using SmartTickets.ML.Training.Pipelines;
using SmartTickets.ML.Training;
using SmartTickets.ML.Hosting;

namespace SmartTickets.ML.Training.Trainers;

/// <summary>
/// Contrat d'un service d'entrainement de modeles ML.NET.
/// Orchestr le pipeline complet : entrainement, evaluation, sauvegarde, invalidation cache.
/// </summary>
public interface ITrainerService
{
    Task<ModelEvaluationResult> TrainAsync(
        ITrainingPipeline pipeline,
        TrainingDataset dataset,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Entraine un modele ML.NET a partir d'un pipeline et d'un dataset.
    /// Effectue automatiquement le split train/test, l'evaluation,
    /// la sauvegarde du modele et l'invalidation du cache.
    /// </summary>
    /// <param name="pipeline">Pipeline d'entrainement configure.</param>
    /// <param name="dataView">Dataset complet (train + test). Le split est effectue automatiquement.</param>
    /// <param name="cancellationToken">Token d'annulation asynchrone.</param>
    /// <returns>Resultat d'evaluation contenant les metriques du modele.</returns>
    /// <exception cref="ArgumentNullException">Si pipeline ou dataView est null.</exception>
    /// <exception cref="SmartTickets.ML.Exceptions.MlTrainingException">Si l'entrainement echoue.</exception>
    Task<ModelEvaluationResult> TrainAsync(
        ITrainingPipeline pipeline,
        IDataView dataView,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Entraine un modele ML.NET avec des datasets deja separes.
    /// Utilise directement les datasets fournis sans split.
    /// </summary>
    /// <param name="pipeline">Pipeline d'entrainement configure.</param>
    /// <param name="trainData">Dataset d'entrainement.</param>
    /// <param name="testData">Dataset de test.</param>
    /// <param name="cancellationToken">Token d'annulation asynchrone.</param>
    /// <returns>Resultat d'evaluation contenant les metriques du modele.</returns>
    /// <exception cref="ArgumentNullException">Si pipeline, trainData ou testData est null.</exception>
    /// <exception cref="SmartTickets.ML.Exceptions.MlTrainingException">Si l'entrainement echoue.</exception>
    Task<ModelEvaluationResult> TrainAsync(
        ITrainingPipeline pipeline,
        IDataView trainData,
        IDataView testData,
        CancellationToken cancellationToken = default);

}
