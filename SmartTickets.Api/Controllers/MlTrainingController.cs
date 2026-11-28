using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Hosting;
using SmartTickets.ML.Training.Pipelines;
using SmartTickets.ML.Training.Trainers;
using Microsoft.ML;

namespace SmartTickets.Api.Controllers;

/// <summary>
/// Controller pour l'entrainement manuel des modeles ML.NET.
/// Permet d'entrainer tous les modeles ou un modele specifique a la demande.
///
/// <para>
/// Requiert que <see cref="ITrainingDataProvider"/> soit enregistre dans le conteneur DI.
/// </para>
/// </summary>
[ApiController]
[Route("api/[controller]")]
[NonController]
[Authorize]
public class MlTrainingController : ControllerBase
{
    private readonly ITrainerService _trainer;
    private readonly IEnumerable<ITrainingPipeline> _pipelines;
    private readonly ITrainingDataProvider _dataProvider;
    private readonly MLContext _mlContext;
    private readonly ILogger<MlTrainingController> _logger;
    private readonly IHostEnvironment _environment;
    private readonly MlOptions _mlOptions;

    /// <summary>
    /// Initialise une nouvelle instance du controller d'entrainement ML.
    /// </summary>
    public MlTrainingController(
        ITrainerService trainer,
        IEnumerable<ITrainingPipeline> pipelines,
        ITrainingDataProvider dataProvider,
        MLContext mlContext,
        ILogger<MlTrainingController> logger,
        IHostEnvironment environment,
        IOptions<MlOptions> mlOptions)
    {
        _trainer = trainer ?? throw new ArgumentNullException(nameof(trainer));
        _pipelines = pipelines ?? throw new ArgumentNullException(nameof(pipelines));
        _dataProvider = dataProvider ?? throw new ArgumentNullException(nameof(dataProvider));
        _mlContext = mlContext ?? throw new ArgumentNullException(nameof(mlContext));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _environment = environment ?? throw new ArgumentNullException(nameof(environment));
        _mlOptions = mlOptions?.Value ?? throw new ArgumentNullException(nameof(mlOptions));
    }

    /// <summary>
    /// Entraine tous les modeles ML disponibles.
    /// </summary>
    /// <returns>Liste des resultats par pipeline (succes ou echec).</returns>
    [HttpPost("train-all")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> TrainAll(CancellationToken ct)
    {
        if (!CanTrainOutsideDevelopment())
            return NotFound();

        var results = new List<TrainingResultDto>();

        foreach (var pipeline in _pipelines)
        {
            try
            {
                _logger.LogInformation(
                    "Demarrage de l'entrainement : {PipelineName}",
                    pipeline.ModelName);

                var dataset = await _dataProvider
                    .LoadTrainingDatasetAsync(pipeline, _mlContext, ct)
                    .ConfigureAwait(false);

                var result = await _trainer
                    .TrainAsync(pipeline, dataset, ct)
                    .ConfigureAwait(false);

                results.Add(new TrainingResultDto
                {
                    Pipeline = pipeline.ModelName,
                    Algorithm = pipeline.AlgorithmName,
                    Success = true,
                    R2 = result.Rsquared,
                    Mae = result.Mae,
                    Rmse = result.Rms,
                    Auc = result.Auc,
                    AuPrc = result.AuPrc,
                    F1Score = result.F1Score,
                    Recall = result.PositiveRecall,
                    DurationMs = result.TrainingDurationMs
                });

                _logger.LogInformation(
                    "Entrainement reussi : {PipelineName} en {DurationMs}ms",
                    pipeline.ModelName,
                    result.TrainingDurationMs);
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning(
                    "Entrainement annule : {PipelineName}",
                    pipeline.ModelName);
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Echec de l'entrainement : {PipelineName}",
                    pipeline.ModelName);

                results.Add(new TrainingResultDto
                {
                    Pipeline = pipeline.ModelName,
                    Algorithm = pipeline.AlgorithmName,
                    Success = false,
                    Error = "L'entraînement ML a échoué. Consultez les journaux du serveur pour plus de détails."
                });
            }
        }

        return Ok(results);
    }

    /// <summary>
    /// Entraine un modele specifique par son nom.
    /// </summary>
    /// <param name="modelName">Nom du modele : SlaRisk, Satisfaction.</param>
    /// <returns>Metriques d'evaluation du modele entraine.</returns>
    [HttpPost("train/{modelName}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> TrainSpecific(string modelName, CancellationToken ct)
    {
        if (!CanTrainOutsideDevelopment())
            return NotFound();

        var pipeline = _pipelines.FirstOrDefault(p =>
            p.ModelName.Equals(modelName, StringComparison.OrdinalIgnoreCase));

        if (pipeline == null)
        {
            _logger.LogWarning(
                "Pipeline '{ModelName}' non trouve",
                modelName);
            return NotFound(new { Message = $"Pipeline '{modelName}' non trouve." });
        }

        _logger.LogInformation(
            "Demarrage de l'entrainement specifique : {PipelineName}",
            pipeline.ModelName);

        var dataset = await _dataProvider
            .LoadTrainingDatasetAsync(pipeline, _mlContext, ct)
            .ConfigureAwait(false);

        var result = await _trainer
            .TrainAsync(pipeline, dataset, ct)
            .ConfigureAwait(false);

        return Ok(new TrainingResultDto
        {
            Pipeline = pipeline.ModelName,
            Algorithm = pipeline.AlgorithmName,
            Success = true,
            R2 = result.Rsquared,
            Mae = result.Mae,
            Rmse = result.Rms,
            Auc = result.Auc,
            AuPrc = result.AuPrc,
            F1Score = result.F1Score,
            Recall = result.PositiveRecall,
            DurationMs = result.TrainingDurationMs
        });
    }

    private bool CanTrainOutsideDevelopment() =>
        _environment.IsDevelopment() || _mlOptions.AllowTrainingOutsideDevelopment;

    /// <summary>
    /// Liste les pipelines d'entrainement disponibles.
    /// </summary>
    [HttpGet("pipelines")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public IActionResult ListPipelines()
    {
        var list = _pipelines.Select(p => new
        {
            p.ModelName,
            p.AlgorithmName,
            p.TaskType,
            p.ModelFileName
        });

        return Ok(list);
    }



    /// <summary>
    /// DTO de resultat d'entrainement pour la serialisation JSON.
    /// </summary>
    private sealed class TrainingResultDto
    {
        public string Pipeline { get; set; } = string.Empty;
        public string Algorithm { get; set; } = string.Empty;
        public bool Success { get; set; }
        public double? R2 { get; set; }
        public double? Mae { get; set; }
        public double? Rmse { get; set; }
        public double? Auc { get; set; }
        public double? AuPrc { get; set; }
        public double? F1Score { get; set; }
        public double? Recall { get; set; }
        public long? DurationMs { get; set; }
        public string? Error { get; set; }
    }

}
