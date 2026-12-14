using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SmartTickets.Core.Entities;
using SmartTickets.Core.DTOs.Report;
using SmartTickets.Core.DTOs.Satisfaction;
using SmartTickets.Core.Interfaces;
using SmartTickets.Core.Enums;
using SmartTickets.Core.DTOs.SlaPrediction;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.Services;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.DTOs;
using SmartTickets.ML.Exceptions;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Ranking.DTOs;
using SmartTickets.ML.Ranking.Services;

namespace SmartTickets.Api.Controllers;

/// <summary>
/// Controller pour les predictions ML sur les tickets.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
public class PredictionsController : ControllerBase
{
    private readonly ISlaPredictionService _slaService;
    private readonly ISatisfactionPredictionService _satisfactionService;
    private readonly ITopsisRankingService _rankingService;
    private readonly IModelProvider _modelProvider;
    private readonly AppDbContext _dbContext;
    private readonly ILogger<PredictionsController> _logger;
    private readonly IWebHostEnvironment _env;
    private readonly DiagnosticSqlCommandInterceptor? _sqlDiagnostics;
    private readonly IReportService? _reportService;
    private readonly PredictiveDashboardService _dashboardService;
    private readonly ISlaPredictionDashboardService _slaPredictionDashboardService;
    private readonly ISatisfactionDashboardService _satisfactionDashboardService;

    /// <summary>
    /// Initialise une nouvelle instance du controller de predictions.
    /// </summary>
    public PredictionsController(
        ISlaPredictionService slaService,
        ISatisfactionPredictionService satisfactionService,
        ITopsisRankingService rankingService,
        IModelProvider modelProvider,
        AppDbContext dbContext,
    ILogger<PredictionsController> logger,
    IWebHostEnvironment env,
    ISlaPredictionDashboardService slaPredictionDashboardService,
    IReportService? reportService = null,
    DiagnosticSqlCommandInterceptor? sqlDiagnostics = null,
    PredictiveDashboardService? dashboardService = null,
    ISatisfactionDashboardService? satisfactionDashboardService = null)
    {
        _slaService = slaService ?? throw new ArgumentNullException(nameof(slaService));
        _satisfactionService = satisfactionService ?? throw new ArgumentNullException(nameof(satisfactionService));
        _rankingService = rankingService ?? throw new ArgumentNullException(nameof(rankingService));
        _modelProvider = modelProvider ?? throw new ArgumentNullException(nameof(modelProvider));
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _env = env ?? throw new ArgumentNullException(nameof(env));
        _reportService = reportService;
        _sqlDiagnostics = sqlDiagnostics;
        _dashboardService = dashboardService ?? new PredictiveDashboardService(
            _dbContext,
            _slaService,
            _satisfactionService,
            new PredictiveDashboardAggregationService(),
            _rankingService,
            _modelProvider,
            new LoggerFactory().CreateLogger<PredictiveDashboardService>());
        _slaPredictionDashboardService = slaPredictionDashboardService
            ?? throw new ArgumentNullException(nameof(slaPredictionDashboardService));
        _satisfactionDashboardService = satisfactionDashboardService ?? new SatisfactionDashboardService(
            _dbContext,
            _satisfactionService,
            new LoggerFactory().CreateLogger<SatisfactionDashboardService>(),
            _modelProvider);
    }

    /// <summary>
    /// Obtient toutes les predictions pour un ticket specifique.
    /// </summary>
    [HttpGet("tickets/{id}/predictions")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPredictions(int id, CancellationToken ct = default)
    {
        var ticket = await LoadTicketWithRelationsAsync(id, ct).ConfigureAwait(false);
        if (ticket == null)
        {
            return NotFound(new { Message = $"Ticket {id} non trouve." });
        }

        if (ticket.Statut != TicketStatus.Ouvert)
        {
            return BadRequest(new
            {
                error = "PredictionNotApplicable",
                message = "Predictions are available only for Open tickets (StatutId=4)."
            });
        }
        if (ticket.DateCreation > DateTime.UtcNow)
        {
            return BadRequest(new
            {
                error = "PredictionNotApplicable",
                message = "Predictions are not available for tickets whose creation time is in the future."
            });
        }

        // Prediction SLA (Autonome)
        var errors = new PredictionsErrorsDto();

        SlaPredictionResponse? sla = null;
        try
        {
            sla = await RunWithTimeout(
                    token => _slaService.PredictAtAsync(ticket, DateTime.UtcNow, token),
                    3000,
                    ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Echec prediction SLA pour ticket {TicketId}", id);
            errors.Errors.Add(new PredictionErrorEntry { ModelName = "SlaRisk", Message = ToClientSafePredictionError(), TicketId = id });
        }

        SatisfactionPredictionResponse? satisfaction = null;
        try
        {
            satisfaction = await RunWithTimeout(
                    token => _satisfactionService.PredictAtAsync(ticket, DateTime.UtcNow, token),
                    3000,
                    ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Echec prediction Satisfaction pour ticket {TicketId}", id);
            errors.Errors.Add(new PredictionErrorEntry { ModelName = "Satisfaction", Message = ToClientSafePredictionError(), TicketId = id });
        }

        return Ok(new TicketPredictionsDto
        {
            TicketId = id,
            RisqueSla = sla,
            Satisfaction = satisfaction,
            Priorisation = null,
            Errors = errors
        });
    }

    /// <summary>
    /// Obtient le classement TOPSIS complet des tickets ouverts.
    /// </summary>
    [HttpGet("ranking")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetRanking([FromQuery] int topN = 0, CancellationToken ct = default)
    {
        if (topN < 0)
        {
            return BadRequest(new
            {
                message = "topN doit être positif ou égal à zéro pour retourner tout le classement."
            });
        }

        var stopwatch = Stopwatch.StartNew();
        if (_env.IsDevelopment())
        {
            _sqlDiagnostics?.Reset();
        }

        var databaseStopwatch = Stopwatch.StartNew();
        var asOf = DateTime.UtcNow;
        var tickets = await _dbContext.Tickets
            .AsNoTracking()
            .Where(t => t.Statut == TicketStatus.Ouvert && t.DateCreation <= asOf)
            .AsSplitQuery()
            .Include(t => t.Client)
            .Include(t => t.Intervention)
            .Include(t => t.AgentPrincipal)
            .Include(t => t.Collaborateurs)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        databaseStopwatch.Stop();

        if (tickets.Count == 0)
        {
            return Ok(new RankingSummaryResponse
            {
                Rankings = Array.Empty<RankingResponse>(),
                TotalPopulation = 0,
                EligibleForRanking = 0,
                ExcludedCount = 0,
                ExclusionReasons = new RankingExclusionReasons()
            });
        }

        RankingSummaryResponse summary;
        try
        {
            summary = await _rankingService
                .RankWithSummaryAsync(tickets, topN: topN, asOf: asOf, cancellationToken: ct)
                .ConfigureAwait(false);
        }
        catch (ArgumentException ex)
        {
            _logger.LogWarning(ex, "Données TOPSIS invalides pour le classement.");
            return UnprocessableEntity(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            _logger.LogError(ex, "Classement TOPSIS indisponible.");
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { message = "Le classement TOPSIS est temporairement indisponible." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Erreur inattendue dans le classement TOPSIS.");
            return StatusCode(StatusCodes.Status500InternalServerError,
                new { message = "Une erreur interne est survenue lors de la priorisation des tickets." });
        }

        stopwatch.Stop();
        if (_env.IsDevelopment() && _sqlDiagnostics is not null)
        {
            Response.Headers["X-Diagnostic-Sql-Query-Count"] = _sqlDiagnostics.CommandCount.ToString();
            Response.Headers["X-Diagnostic-Elapsed-Ms"] = stopwatch.Elapsed.TotalMilliseconds.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
            Response.Headers["X-Diagnostic-Ticket-Count"] = tickets.Count.ToString();
        }

        return Ok(summary);
    }

    [HttpGet("ranking/diagnostic")]
    [NonAction]
    public async Task<IActionResult> GetRankingDiagnostic(
        [FromQuery] DateTime? asOf = null,
        CancellationToken ct = default)
    {
        if (!_env.IsDevelopment())
            return NotFound();
        if (_sqlDiagnostics is null)
            return StatusCode(StatusCodes.Status503ServiceUnavailable);

        var stopwatch = Stopwatch.StartNew();
        _sqlDiagnostics.Reset();
        var databaseStopwatch = Stopwatch.StartNew();
        var effectiveAsOf = asOf ?? DateTime.UtcNow;
        var tickets = await _dbContext.Tickets
            .AsNoTracking()
            .Where(t => t.Statut == TicketStatus.Ouvert && t.DateCreation <= effectiveAsOf)
            .AsSplitQuery()
            .Include(t => t.Client)
            .Include(t => t.Intervention)
            .Include(t => t.Collaborateurs)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        databaseStopwatch.Stop();

        var snapshot = await _rankingService
            .RankDiagnosticAsync(tickets, effectiveAsOf, ct)
            .ConfigureAwait(false);
        var connection = _dbContext.Database.GetDbConnection();
        snapshot.DatabaseIdentity = $"{connection.DataSource}/{connection.Database}";
        snapshot.Environment = _env.EnvironmentName;
        snapshot.CodeVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unknown";
        snapshot.CodeCommit = Environment.GetEnvironmentVariable("SMARTTICKETS_CODE_COMMIT") ?? "not-embedded";
        stopwatch.Stop();
        snapshot.SqlQueryCount = _sqlDiagnostics.CommandCount;
        snapshot.ElapsedMilliseconds = stopwatch.Elapsed.TotalMilliseconds;
        snapshot.DatabaseMilliseconds = databaseStopwatch.Elapsed.TotalMilliseconds;

        return Ok(snapshot);
    }

    /// <summary>
    /// Obtient le dashboard predictif pour tous les tickets ouverts.
    /// </summary>
    [HttpGet("dashboard")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetDashboard(CancellationToken ct)
    {
        return Ok(await _dashboardService.BuildDashboardAsync(ct).ConfigureAwait(false));
    }

    [HttpGet("sla-dashboard")]
    [ProducesResponseType(typeof(SlaPredictionDashboardResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status410Gone)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<SlaPredictionDashboardResponse>> GetSlaDashboard(
        [FromQuery] SlaRiskTicketQuery? query = null,
        CancellationToken ct = default)
    {
        try
        {
            return Ok(await _slaPredictionDashboardService.GetAsync(query, ct).ConfigureAwait(false));
        }
        catch (DashboardRunUnavailableException exception)
        {
            return StatusCode(StatusCodes.Status410Gone, new
            {
                error = "DashboardRunUnavailable",
                message = exception.Message
            });
        }
        catch (SlaDashboardModelGenerationChangedException exception)
        {
            _logger.LogWarning(exception, "La génération SLA a changé pendant la création du dashboard.");
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                error = "DashboardModelGenerationChanged",
                message = exception.Message
            });
        }
    }

    [HttpGet("critical-priority-notifications")]
    [ProducesResponseType(typeof(CriticalPriorityNotificationsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<CriticalPriorityNotificationsResponse>> GetCriticalPriorityNotifications(
        [FromQuery] DateTimeOffset weekStartUtc,
        CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        weekStartUtc = weekStartUtc.ToUniversalTime();
        if (weekStartUtc > now || weekStartUtc < now.AddDays(-7))
        {
            return BadRequest(new { message = "WeekStartUtc doit se situer dans les sept derniers jours." });
        }

        return Ok(await _slaPredictionDashboardService
            .GetCriticalPriorityNotificationsAsync(weekStartUtc, ct)
            .ConfigureAwait(false));
    }

    [HttpGet("satisfaction-dashboard")]
    [ProducesResponseType(typeof(SatisfactionDashboardResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status410Gone)]
    public async Task<ActionResult<SatisfactionDashboardResponse>> GetSatisfactionDashboard(
        [FromQuery] SatisfactionTicketQuery? query = null,
        CancellationToken ct = default)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        try
        {
            return Ok(await _satisfactionDashboardService.GetAsync(query, ct).ConfigureAwait(false));
        }
        catch (DashboardRunUnavailableException exception)
        {
            return StatusCode(StatusCodes.Status410Gone, new
            {
                error = "DashboardRunUnavailable",
                message = exception.Message
            });
        }
        catch (ArgumentOutOfRangeException exception)
        {
            return BadRequest(new { message = exception.Message });
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new { message = exception.Message });
        }
    }

    private static string ToClientSafePredictionError() =>
        "La prédiction ML a échoué. Consultez les journaux du serveur pour plus de détails.";

    private void PopulateModelSummaries(ModelMetricsDTO metrics)
    {
        foreach (var modelName in new[] { "SlaRisk", "Satisfaction" })
        {
            var metadata = _modelProvider.GetMetadata(modelName);
            // Training reports are not authority. The model provider metadata is
            // the only runtime source for the loaded model's report.
            var report = metadata?.Report;
            var quality = report?.DatasetQuality;
            var qualityStatus = quality == null
                ? "unknown"
                : quality.BlockingIssues.Count > 0
                    ? "blocked"
                    : quality.Warnings.Count > 0 ? "warning" : "ready";
            var isStale = IsModelStale(modelName, metadata?.TrainedOn, report);
#pragma warning disable CS0618
            metrics.Models[modelName] = new ModelTrainingSummaryDTO
            {
                IsLoaded = _modelProvider.IsModelAvailable(modelName),
                QualityStatus = qualityStatus,
                IsStale = isStale,
                PromotionDecision = metadata?.ProductionPromotionStatus.ToLowerInvariant() ?? "unknown",
                Version = metadata?.Version,
                TrainedOn = metadata?.TrainedOn ?? report?.GeneratedAt,
                TrainingSamples = report?.TrainSamples,
                ValidationSamples = report?.ValidationSamples > 0 ? report.ValidationSamples : 0,
                FinalTestSamples = report?.FinalTestSamples > 0 ? report.FinalTestSamples : 0,
                TestSamples = report?.ValidationSamples > 0 ? report.ValidationSamples : null,
                EvaluationSet = string.IsNullOrWhiteSpace(report?.EvaluationSet) ? "Validation" : report.EvaluationSet,
                R2 = report?.RegressionMetrics?.RSquared,
                Mae = report?.RegressionMetrics?.MeanAbsoluteError,
                Rmse = report?.RegressionMetrics?.RootMeanSquaredError,
                MedianAbsoluteError = report?.RegressionMetrics?.MedianAbsoluteError,
                P90AbsoluteError = report?.RegressionMetrics?.P90AbsoluteError,
                P95AbsoluteError = report?.RegressionMetrics?.P95AbsoluteError,
                MeanBias = report?.RegressionMetrics?.MeanBias,
                Auc = report?.BinaryMetrics?.AreaUnderRocCurve,
                AuPrc = report?.BinaryMetrics?.AreaUnderPrecisionRecallCurve,
                F1 = report?.BinaryMetrics?.F1Score,
                Recall = report?.BinaryMetrics?.PositiveRecall,
                BrierScore = report?.BinaryMetrics?.BrierScore,
                PrecisionAtK = report?.BinaryMetrics?.PrecisionAtK,
                DatasetFingerprint = quality?.DatasetFingerprint,
                DatasetQuality = quality == null ? null : new DatasetQualitySummaryDTO
                {
                    SampleCount = quality.SampleCount,
                    DuplicateRatio = quality.DuplicateRatio,
                    PositiveLabelRatio = quality.PositiveLabelRatio,
                    WarningCount = quality.Warnings.Count,
                    BlockingIssueCount = quality.BlockingIssues.Count
                },
                StatisticalEvaluation = report?.StatisticalEvaluation is null
                    ? null
                    : new StatisticalEvaluationSummaryDTO
                    {
                        Repetitions = report.StatisticalEvaluation.Repetitions,
                        StatisticalEvaluationMode = report.StatisticalEvaluation.StatisticalEvaluationMode,
                        IsStable = report.StatisticalEvaluation.IsStable,
                        MaximumRelativeStandardDeviation = report.StatisticalEvaluation.MaximumRelativeStandardDeviation,
                        Metrics = report.StatisticalEvaluation.Metrics.ToDictionary(
                            entry => entry.Key,
                            entry => new MetricStatisticsDTO
                            {
                                Mean = entry.Value.Mean,
                                StandardDeviation = entry.Value.StandardDeviation,
                                ConfidenceInterval95Lower = entry.Value.ConfidenceInterval95Lower,
                                ConfidenceInterval95Upper = entry.Value.ConfidenceInterval95Upper
                            },
                            StringComparer.OrdinalIgnoreCase)
                    }
            };
#pragma warning restore CS0618
        }
    }

    private static bool IsModelStale(string modelName, DateTime? trainedOn, TrainingReport? report)
    {
        var effectiveTrainingDate = new[]
        {
            trainedOn,
            report?.GeneratedAt
        }
        .Where(d => d.HasValue)
        .Select(d => d!.Value)
        .DefaultIfEmpty(DateTime.MinValue)
        .Max();

        if (effectiveTrainingDate == DateTime.MinValue)
        {
            return false;
        }

        return effectiveTrainingDate < DateTime.UtcNow.AddDays(-30);
    }

    /// <summary>
    /// Legacy endpoint retained for existing clients. Predictions are now computed on demand.
    /// </summary>
    [HttpPost("tickets/{id}/invalidate-cache")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> InvalidateCache(int id, CancellationToken ct = default)
    {
        var exists = await _dbContext.Tickets.AnyAsync(t => t.Id == id, ct).ConfigureAwait(false);
        if (!exists)
            return NotFound(new { Message = $"Ticket {id} non trouve." });

        return Ok(new { Message = "Aucun cache de resultats de prediction n'est actif; les prochaines predictions seront recalculees." });
    }

    private async Task<Ticket?> LoadTicketWithRelationsAsync(int id, CancellationToken ct = default)
    {
        return await _dbContext.Tickets
            .AsNoTracking()
            .Include(t => t.Client)
            .Include(t => t.AgentPrincipal)
            .Include(t => t.Intervention)
            .Include(t => t.Collaborateurs)
            .FirstOrDefaultAsync(t => t.Id == id, ct)
            .ConfigureAwait(false);
    }

    // Helper to run prediction tasks with a per-call timeout (ms).
    // On timeout, throw a TimeoutException so callers can capture it and populate Errors details.
    private async Task<T?> RunWithTimeout<T>(
        Func<CancellationToken, Task<T>> func,
        int timeoutMs,
        CancellationToken requestCancellationToken)
    {
        ArgumentNullException.ThrowIfNull(func);
        if (timeoutMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(timeoutMs));

        using var timeoutCancellation = CancellationTokenSource.CreateLinkedTokenSource(requestCancellationToken);
        var task = func(timeoutCancellation.Token);
        var timeoutTask = Task.Delay(timeoutMs, requestCancellationToken);
        var completedTask = await Task.WhenAny(task, timeoutTask).ConfigureAwait(false);
        requestCancellationToken.ThrowIfCancellationRequested();
        if (completedTask == task)
        {
            return await task.ConfigureAwait(false);
        }

        timeoutCancellation.Cancel();
        ObserveFault(task);
        var exception = new TimeoutException($"Prediction timed out after {timeoutMs}ms.");
        _logger.LogWarning(exception, "Prediction timed out after {Timeout}ms", timeoutMs);
        throw exception;
    }

    private static void ObserveFault(Task task)
    {
        _ = task.ContinueWith(
            completed =>
            {
                _ = completed.Exception;
            },
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    /// <summary>
    /// DTO agrege des predictions d'un ticket.
    /// </summary>
    private sealed class TicketPredictionsDto
    {
        public int TicketId { get; set; }
        public SlaPredictionResponse? RisqueSla { get; set; }
        public SatisfactionPredictionResponse? Satisfaction { get; set; }
        public RankingResponse? Priorisation { get; set; }
        public PredictionsErrorsDto Errors { get; set; } = new PredictionsErrorsDto();
    }

    private sealed class PredictionsErrorsDto
    {
        public PredictionsErrorsDto()
        {
            Errors = new List<PredictionErrorEntry>();
        }

        public List<PredictionErrorEntry> Errors { get; set; }
    }

    private sealed class PredictionErrorEntry
    {
        public string ModelName { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public int? TicketId { get; set; }
    }
}
