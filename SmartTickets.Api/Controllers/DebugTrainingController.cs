using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartTickets.ML.Training.Trainers;
using SmartTickets.ML.Training.Pipelines;
using Microsoft.ML;
using SmartTickets.ML.Hosting;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;
using SmartTickets.Infrastructure.Data;
using SmartTickets.ML.DTOs;
using SmartTickets.ML.Interfaces;

namespace SmartTickets.Api.Controllers;

/// <summary>
/// Development-only model training helper.
/// It is intentionally generic and limited to local validation; it is not an operational
/// Champion/Challenger, certification, readiness, or promotion workflow.
/// </summary>
[ApiController]
[Route("api/debug")]
[NonController]
[Authorize]
public class DebugTrainingController : ControllerBase
{
    private readonly ITrainerService _trainer;
    private readonly IEnumerable<ITrainingPipeline> _pipelines;
    private readonly ITrainingDataProvider _dataProvider;
    private readonly MLContext _mlContext;
    private readonly IWebHostEnvironment _env;
    private readonly AppDbContext _dbContext;
    private readonly IOptions<SmartTickets.ML.Configuration.MlOptions> _mlOptions;
    private readonly ISlaPredictionService _slaService;
    private readonly ILogger<DebugTrainingController> _logger;

    public DebugTrainingController(
        ITrainerService trainer,
        IEnumerable<ITrainingPipeline> pipelines,
        ITrainingDataProvider dataProvider,
        MLContext mlContext,
    IWebHostEnvironment env,
    AppDbContext dbContext,
    IOptions<SmartTickets.ML.Configuration.MlOptions> mlOptions,
    ISlaPredictionService slaService,
    ILogger<DebugTrainingController> logger)
    {
    _trainer = trainer ?? throw new ArgumentNullException(nameof(trainer));
    _pipelines = pipelines ?? throw new ArgumentNullException(nameof(pipelines));
    _dataProvider = dataProvider ?? throw new ArgumentNullException(nameof(dataProvider));
    _mlContext = mlContext ?? throw new ArgumentNullException(nameof(mlContext));
    _env = env ?? throw new ArgumentNullException(nameof(env));
    _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    _mlOptions = mlOptions ?? throw new ArgumentNullException(nameof(mlOptions));
    _slaService = slaService ?? throw new ArgumentNullException(nameof(slaService));
    _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    [HttpPost("train-all")]
    public async Task<IActionResult> TrainAllDebug(CancellationToken ct)
    {
        if (!_env.IsDevelopment())
            return NotFound();

        var results = new List<object>();
        foreach (var pipeline in _pipelines)
        {
            try
            {
                var dataset = await _dataProvider.LoadTrainingDatasetAsync(pipeline, _mlContext, ct).ConfigureAwait(false);
                var result = await _trainer.TrainAsync(pipeline, dataset, ct).ConfigureAwait(false);

                results.Add(new
                {
                    Pipeline = pipeline.ModelName,
                    Algorithm = pipeline.AlgorithmName,
                    Success = true,
                    R2 = SanitizeMetric(result.Rsquared),
                    Mae = SanitizeMetric(result.Mae),
                    Rmse = SanitizeMetric(result.Rms),
                    Auc = SanitizeMetric(result.Auc),
                    AuPrc = SanitizeMetric(result.AuPrc),
                    F1Score = SanitizeMetric(result.F1Score),
                    Recall = SanitizeMetric(result.PositiveRecall),
                    DurationMs = result.TrainingDurationMs
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Debug training failed for pipeline {PipelineName}", pipeline.ModelName);
                results.Add(new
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

    [HttpPost("train/{modelName}")]
    public async Task<IActionResult> TrainDebug(string modelName, CancellationToken ct)
    {
        // Protect: only available in Development
        if (!_env.IsDevelopment())
            return NotFound();

        var pipeline = _pipelines.FirstOrDefault(p => p.ModelName.Equals(modelName, StringComparison.OrdinalIgnoreCase));
        if (pipeline == null)
            return NotFound(new { Message = $"Pipeline '{modelName}' non trouve." });

        var dataset = await _dataProvider.LoadTrainingDatasetAsync(pipeline, _mlContext, ct).ConfigureAwait(false);
        var result = await _trainer.TrainAsync(pipeline, dataset, ct).ConfigureAwait(false);

        return Ok(new {
            Pipeline = pipeline.ModelName,
            Algorithm = pipeline.AlgorithmName,
            Success = true,
            R2 = SanitizeMetric(result.Rsquared),
            Mae = SanitizeMetric(result.Mae),
            Rmse = SanitizeMetric(result.Rms),
            Auc = SanitizeMetric(result.Auc),
            AuPrc = SanitizeMetric(result.AuPrc),
            F1Score = SanitizeMetric(result.F1Score),
            Recall = SanitizeMetric(result.PositiveRecall),
            DurationMs = result.TrainingDurationMs
        });
    }

    [HttpPost("slarisk/calibrate-threshold")]
    public async Task<IActionResult> CalibrateSlaRiskThreshold(CancellationToken ct)
    {
        if (!_env.IsDevelopment())
            return NotFound();

        // Load closed tickets and determine chronological split
        var closed = await _dbContext.Tickets
            .AsNoTracking()
            .Where(t => t.DateFermeture != null)
            .OrderBy(t => t.DateCreation)
            .Select(t => new { t.Id, t.DateCreation })
            .ToListAsync(ct)
            .ConfigureAwait(false);

                    if (closed.Count == 0)
            return BadRequest(new { Message = "No closed tickets available for SlaRisk calibration." });

        var total = closed.Count;
        var testCount = Math.Max(1, (int)Math.Floor(total * 0.15));
        var valCount = Math.Max(1, (int)Math.Floor(total * 0.15));
        var trainCount = total - testCount - valCount;
        if (trainCount <= 0 || valCount <= 0 || testCount <= 0)
            return BadRequest(new { Message = "Dataset too small to build 70/15/15 split. Increase data size or adjust fractions." });

        var trainIds = closed.Take(trainCount).Select(x => x.Id).ToList();
        var valIds = closed.Skip(trainCount).Take(valCount).Select(x => x.Id).ToList();
        var testIds = closed.Skip(trainCount + valCount).Take(testCount).Select(x => x.Id).ToList();

        // Collect validation records (TrueLabel + Probability)
        var valRecords = new List<(int TicketId, bool TrueLabel, float Probability)>();

        var valTickets = await _dbContext.Tickets
            .AsNoTracking()
            .Include(t => t.Client)
            .Include(t => t.AgentPrincipal)
            .Include(t => t.Intervention)
            .Include(t => t.Collaborateurs)
            .Where(t => valIds.Contains(t.Id))
            .ToListAsync(ct)
            .ConfigureAwait(false);

        if (valTickets.Count == 0)
            return BadRequest(new { Message = "No validation tickets found for calibration." });

        // Resolve a scoped prediction service to avoid sharing the controller's DbContext instance with predictor internals
        using (var scope = HttpContext.RequestServices.CreateScope())
        {
            var scopedSlaService = scope.ServiceProvider.GetRequiredService<ISlaPredictionService>();
            foreach (var ticket in valTickets)
            {
                SlaPredictionResponse? slaResp = null;
                try
                {
                    slaResp = await RunWithTimeout(
                        token => scopedSlaService.PredictAtAsync(ticket, DateTime.UtcNow, token),
                        3000,
                        ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception)
                {
                    continue;
                }

                if (slaResp == null
                    || slaResp.StatutPrediction != SlaPredictionStatuses.FutureBreachRisk
                    || !slaResp.ProbabiliteDepassement.HasValue
                    || ticket.DateFermeture == null
                    || ticket.Client == null)
                    continue;

                var maxHours = ticket.Client.MaxHeuresTraitementTicket;
                var trueLabel = SmartTickets.ML.Utilities.FeatureCalculator.IsSlaBreached(ticket.DateCreation, ticket.DateFermeture, maxHours);

                valRecords.Add((ticket.Id, trueLabel, slaResp.ProbabiliteDepassement.Value));
            }
        }

        if (valRecords.Count == 0)
            return BadRequest(new { Message = "No valid records collected in validation partition for calibration." });

        // Grid search thresholds 0.01..0.50 step 0.01 on validation partition
        var thresholds = new List<double>();
        for (double t = 0.01; t <= 0.50; t += 0.01) thresholds.Add(Math.Round(t, 3));

        var perThreshold = new List<object>();
        double bestF2 = double.NegativeInfinity;
        double bestThreshold = -1;
        double bestRecall = -1;
        foreach (var t in thresholds)
        {
            int TP = 0, TN = 0, FP = 0, FN = 0;
            foreach (var r in valRecords)
            {
                var pred = r.Probability >= t;
                if (pred && r.TrueLabel) TP++;
                else if (pred && !r.TrueLabel) FP++;
                else if (!pred && r.TrueLabel) FN++;
                else TN++;
            }
            double precision = TP + FP > 0 ? (double)TP / (TP + FP) : 0.0;
            double recall = TP + FN > 0 ? (double)TP / (TP + FN) : 0.0;
            double f1 = precision + recall > 0 ? 2.0 * precision * recall / (precision + recall) : 0.0;
            double f2 = precision + recall > 0 ? (1 + 4.0) * precision * recall / (4.0 * precision + recall) : 0.0;
            double alertRate = (double)(TP + FP) / valRecords.Count;

            perThreshold.Add(new { Threshold = t, TP, FP, TN, FN, Precision = precision, Recall = recall, F1 = f1, F2 = f2, AlertRate = alertRate });

            // Selection: best F2, tie-breaker recall, avoid trivial all-alert threshold
            if (f2 > bestF2 || (Math.Abs(f2 - bestF2) < 1e-9 && recall > bestRecall))
            {
                if (alertRate < 0.99)
                {
                    bestF2 = f2;
                    bestThreshold = t;
                    bestRecall = recall;
                }
            }
        }

        if (bestThreshold <= 0)
            return BadRequest(new { Message = "No acceptable threshold found on validation (possible trivial solutions)." });

        // Evaluate selected threshold on TEST partition (independent)
        var testRecords = new List<(int TicketId, bool TrueLabel, float Probability, bool ModelPrediction)>();

        var testTickets = await _dbContext.Tickets
            .AsNoTracking()
            .Include(t => t.Client)
            .Include(t => t.AgentPrincipal)
            .Include(t => t.Intervention)
            .Include(t => t.Collaborateurs)
            .Where(t => testIds.Contains(t.Id))
            .ToListAsync(ct)
            .ConfigureAwait(false);

        if (testTickets.Count == 0)
            return BadRequest(new { Message = "No test tickets found for final evaluation." });

        using (var scope = HttpContext.RequestServices.CreateScope())
        {
            var scopedSlaService = scope.ServiceProvider.GetRequiredService<ISlaPredictionService>();
            foreach (var ticket in testTickets)
            {
                SlaPredictionResponse? slaResp = null;
                try
                {
                    slaResp = await RunWithTimeout(
                        token => scopedSlaService.PredictAtAsync(ticket, DateTime.UtcNow, token),
                        3000,
                        ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception)
                {
                    continue;
                }

                if (slaResp == null
                    || slaResp.StatutPrediction != SlaPredictionStatuses.FutureBreachRisk
                    || !slaResp.ProbabiliteDepassement.HasValue
                    || ticket.DateFermeture == null
                    || ticket.Client == null)
                    continue;

                var maxHours = ticket.Client.MaxHeuresTraitementTicket;
                var trueLabel = SmartTickets.ML.Utilities.FeatureCalculator.IsSlaBreached(ticket.DateCreation, ticket.DateFermeture, maxHours);
                var modelPred = slaResp.SlaDepassePredite;

                testRecords.Add((ticket.Id, trueLabel, slaResp.ProbabiliteDepassement.Value, modelPred));
            }
        }

        if (testRecords.Count == 0)
            return BadRequest(new { Message = "No valid records collected in test partition for final evaluation." });

        // Helper to compute confusion and derived metrics
        static (int TP, int FP, int TN, int FN) Confusion(IEnumerable<(bool TrueLabel, bool Pred)> rows)
        {
            int TP = 0, FP = 0, TN = 0, FN = 0;
            foreach (var r in rows)
            {
                if (r.Pred && r.TrueLabel) TP++;
                else if (r.Pred && !r.TrueLabel) FP++;
                else if (!r.Pred && r.TrueLabel) FN++;
                else TN++;
            }
            return (TP, FP, TN, FN);
        }

        static (double Precision, double Recall, double F1, double F2) MetricsFromConfusion(int TP, int FP, int TN, int FN)
        {
            double precision = TP + FP > 0 ? (double)TP / (TP + FP) : 0.0;
            double recall = TP + FN > 0 ? (double)TP / (TP + FN) : 0.0;
            double f1 = precision + recall > 0 ? 2.0 * precision * recall / (precision + recall) : 0.0;
            double f2 = precision + recall > 0 ? (1 + 4.0) * precision * recall / (4.0 * precision + recall) : 0.0;
            return (precision, recall, f1, f2);
        }

        // BEFORE (model's binary decision) confusion on test
        var beforeRows = testRecords.Select(r => (TrueLabel: r.TrueLabel, Pred: r.ModelPrediction));
        var (bTP, bFP, bTN, bFN) = Confusion(beforeRows);
        var (bPrec, bRec, bF1, bF2) = MetricsFromConfusion(bTP, bFP, bTN, bFN);
        var bAlertRate = (double)(bTP + bFP) / testRecords.Count;

        // AFTER (apply calibrated threshold) confusion on test
        var afterRows = testRecords.Select(r => (TrueLabel: r.TrueLabel, Pred: r.Probability >= (float)bestThreshold));
        var (aTP, aFP, aTN, aFN) = Confusion(afterRows);
        var (aPrec, aRec, aF1, aF2) = MetricsFromConfusion(aTP, aFP, aTN, aFN);
        var aAlertRate = (double)(aTP + aFP) / testRecords.Count;

        // Compute AUC and Brier on test partition using MLContext evaluation utilities
        var evalRows = testRecords.Select(r => new { Label = r.TrueLabel, Score = r.Probability, Probability = r.Probability, PredictedLabel = r.ModelPrediction }).ToList();
        var evalDv = _mlContext.Data.LoadFromEnumerable(evalRows);
        var binaryMetrics = _mlContext.BinaryClassification.Evaluate(evalDv, labelColumnName: "Label", scoreColumnName: "Score");

        var brier = testRecords.Average(r => Math.Pow(r.Probability - (r.TrueLabel ? 1.0f : 0.0f), 2));

        var report = new
        {
            GeneratedAt = DateTime.UtcNow,
            Total = total,
            TrainCount = trainCount,
            ValidationCount = valRecords.Count,
            ValidationPositives = valRecords.Count(r => r.TrueLabel),
            TestCount = testRecords.Count,
            TestPositives = testRecords.Count(r => r.TrueLabel),
            SelectedThreshold = bestThreshold,
            Validation = new { PerThreshold = perThreshold },
            TestBefore = new { TP = bTP, FP = bFP, TN = bTN, FN = bFN, Precision = bPrec, Recall = bRec, F1 = bF1, F2 = bF2, AlertRate = bAlertRate },
            TestAfter = new { TP = aTP, FP = aFP, TN = aTN, FN = aFN, Precision = aPrec, Recall = aRec, F1 = aF1, F2 = aF2, AlertRate = aAlertRate },
            Auc = binaryMetrics.AreaUnderRocCurve,
            Brier = brier
        };

        var reportsPath = _mlOptions.Value.ReportsPath ?? "artifacts/training/reports";
        Directory.CreateDirectory(reportsPath);
        var fileName = Path.Combine(reportsPath, $"SlaRisk_ThresholdCalibration_{DateTime.UtcNow:yyyyMMdd_HHmmss}.json");
        await System.IO.File.WriteAllTextAsync(fileName, System.Text.Json.JsonSerializer.Serialize(report, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }), ct).ConfigureAwait(false);

        // Persist DecisionThreshold into appsettings.Development.json for development convenience
        try
        {
            var appSettingsPath = Path.Combine(_env.ContentRootPath, "appsettings.Development.json");
            if (System.IO.File.Exists(appSettingsPath) && bestThreshold > 0)
            {
                var text = await System.IO.File.ReadAllTextAsync(appSettingsPath, ct).ConfigureAwait(false);
                var dict = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object>>(text) ?? new();
                if (!dict.ContainsKey("MachineLearning")) dict["MachineLearning"] = new Dictionary<string, object>();
                var ml = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object>>(System.Text.Json.JsonSerializer.Serialize(dict["MachineLearning"]));
                if (!ml!.ContainsKey("SlaRisk")) ml["SlaRisk"] = new Dictionary<string, object>();
                var sla = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object>>(System.Text.Json.JsonSerializer.Serialize(ml["SlaRisk"]));
                if (!sla!.ContainsKey("Hyperparameters")) sla["Hyperparameters"] = new Dictionary<string, object>();
                var hyper = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object>>(System.Text.Json.JsonSerializer.Serialize(sla["Hyperparameters"]));
                hyper!["DecisionThreshold"] = bestThreshold;
                sla["Hyperparameters"] = hyper;
                ml["SlaRisk"] = sla;
                dict["MachineLearning"] = ml;
                var newText = System.Text.Json.JsonSerializer.Serialize(dict, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
                await System.IO.File.WriteAllTextAsync(appSettingsPath, newText, ct).ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
            // Non-fatal: log and continue
        }

        return Ok(new { Message = "Calibration complete (70/15/15)", ReportPath = fileName, SelectedThreshold = bestThreshold });
        }

    // Helper to run prediction tasks with a per-call timeout (ms). Local copy to avoid cross-controller coupling.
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

    private static double? SanitizeMetric(double? value)
    {
        if (!value.HasValue)
            return null;

        var v = value.Value;
        if (double.IsNaN(v) || double.IsInfinity(v))
            return null;
        return v;
    }
}
