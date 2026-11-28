using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Training.Pipelines;
using SmartTickets.ML.Training.Trainers;

namespace SmartTickets.ML.Hosting;

/// <summary>
/// Optional training infrastructure retained for future simplification.
/// This service is intentionally not part of the active runtime lifecycle and remains disabled
/// by configuration; it does not represent the Champion/Challenger, certification, or benchmark
/// workflow that historically existed around model lifecycle management.
///
/// <para>
/// <strong>Prerequis :</strong> un <see cref="ITrainingDataProvider"/> doit etre
/// enregistre dans le conteneur DI. Ce service est responsable du chargement
/// des donnees depuis la base de donnees vers un IDataView ML.NET.
/// </para>
///
/// <para>
/// Le service itere sur tous les <see cref="ITrainingPipeline"/> enregistres
/// et declenche l'entrainement pour chacun. En cas d'echec sur un pipeline,
/// le service passe au suivant (tolerance aux pannes partielles).
/// </para>
///
/// <para>
/// Chaque pipeline est traite dans un scope DI <strong>distinct</strong> pour garantir
/// l'isolation maximale et la liberation rapide des ressources (DbContext, memoire).
/// </para>
///
/// <para>
/// L'intervalle entre deux cycles d'entrainement est configure via
/// <see cref="MlOptions.RetrainingInterval"/> (defaut : 24 heures).
/// Le premier entrainement peut etre immediat ou differre selon
/// <see cref="MlOptions.TrainImmediatelyOnStartup"/>.
/// </para>
/// </summary>
public class ModelTrainingHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOptions<MlOptions> _options;
    private readonly ILogger<ModelTrainingHostedService> _logger;

    /// <summary>
    /// Initialise une nouvelle instance du service d'auto-training.
    /// </summary>
    public ModelTrainingHostedService(
        IServiceScopeFactory scopeFactory,
        IOptions<MlOptions> options,
        ILogger<ModelTrainingHostedService> logger)
    {
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Value.EnableAutoTraining)
        {
            _logger.LogInformation("Auto-training desactive dans la configuration MachineLearning. Service inactif.");
            return;
        }

        var interval = _options.Value.RetrainingInterval;
        var immediate = _options.Value.TrainImmediatelyOnStartup;

        _logger.LogInformation(
            "Auto-training demarre. Intervalle : {Interval}. Entrainement immediat : {Immediate}.",
            interval,
            immediate);

        // Premier cycle : immediat ou apres l'intervalle selon la configuration
        if (immediate)
        {
            _logger.LogInformation("Entrainement immediat au demarrage active.");
            await RunTrainingCycleAsync(stoppingToken).ConfigureAwait(false);
        }
        else
        {
            _logger.LogInformation(
                "Attente de {Interval} avant le premier entrainement.",
                interval);
            await Task.Delay(interval, stoppingToken).ConfigureAwait(false);
            await RunTrainingCycleAsync(stoppingToken).ConfigureAwait(false);
        }

        // Boucle periodique
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(interval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            try
            {
                await RunTrainingCycleAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("Auto-training annule par demande d'arret.");
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Echec du cycle d'auto-training.");
            }
        }

        _logger.LogInformation("Auto-training arrete.");
    }

    /// <summary>
    /// Execute un cycle d'entrainement complet sur tous les pipelines.
    /// Chaque pipeline est traite dans un <strong>scope DI distinct</strong>
    /// pour garantir l'isolation et la liberation rapide des ressources.
    /// </summary>
    private async Task RunTrainingCycleAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Demarrage d'un cycle d'auto-training.");

        // Recuperer la liste des pipelines dans un scope temporaire
        IEnumerable<ITrainingPipeline> pipelines;
        using (var listScope = _scopeFactory.CreateScope())
        {
            pipelines = listScope.ServiceProvider
                .GetRequiredService<IEnumerable<ITrainingPipeline>>()
                .ToList();
        }

        foreach (var pipeline in pipelines)
        {
            if (stoppingToken.IsCancellationRequested)
            {
                _logger.LogInformation("Cycle d'auto-training interrompu.");
                break;
            }

            // UN SCOPE PAR PIPELINE : isolation maximale
            using var pipelineScope = _scopeFactory.CreateScope();

            _logger.LogInformation(
                "Auto-training du modele {ModelName} ({Algorithm}) — TaskType: {TaskType}",
                pipeline.ModelName,
                pipeline.AlgorithmName,
                pipeline.TaskType);

            try
            {
                var dataProvider = pipelineScope.ServiceProvider
                    .GetRequiredService<ITrainingDataProvider>();
                var trainer = pipelineScope.ServiceProvider
                    .GetRequiredService<ITrainerService>();
                var mlContext = pipelineScope.ServiceProvider
                    .GetRequiredService<Microsoft.ML.MLContext>();

                var dataset = await dataProvider.LoadTrainingDatasetAsync(
                    pipeline, mlContext, stoppingToken).ConfigureAwait(false);

                var result = await trainer.TrainAsync(
                    pipeline, dataset, stoppingToken).ConfigureAwait(false);

                _logger.LogInformation(
                    "Auto-training du modele {ModelName} reussi en {DurationMs}ms. " +
                    "TestSetSize: {TestSetSize}, TaskType: {TaskType}",
                    pipeline.ModelName,
                    result.TrainingDurationMs,
                    result.TestSetSize,
                    result.TaskType);
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Echec de l'auto-training du modele {ModelName}. Passage au pipeline suivant.",
                    pipeline.ModelName);
                // Continue avec le pipeline suivant — tolerance aux pannes partielles
            }

            // Le scope est dispose ici : DbContext, memoire, ressources liberes
            // avant de passer au pipeline suivant
        }

        _logger.LogInformation("Cycle d'auto-training termine.");
    }
}
