using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.ML;
using Microsoft.Extensions.ML;
using SmartTickets.ML.Hosting;
using System.Reflection;
using SmartTickets.ML.Training.Quality;
using SmartTickets.ML.Training.Trainers;

namespace SmartTickets.Api.Controllers
{
    [ApiController]
    [Route("api/debug")]
    [NonController]
    public class DebugDatasetController : ControllerBase
    {
        // Strongly-typed row used for evaluation IDataView creation
        private class EvalRow
        {
            public bool Label { get; set; }
            public bool PredictedLabel { get; set; }
            public float Probability { get; set; }
            public float Score { get; set; }
            public DateTime DateCreation { get; set; }
        }

        [HttpPost("slarisk/dataset-quality")]
        public async Task<IActionResult> SlaRiskDatasetQuality(CancellationToken ct)
        {
            // Development-only protection
            var env = HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>();
            if (!env.IsDevelopment())
                return NotFound();

            var pipelines = HttpContext.RequestServices.GetRequiredService<System.Collections.Generic.IEnumerable<SmartTickets.ML.Training.Pipelines.ITrainingPipeline>>();
            var pipeline = pipelines.FirstOrDefault(p => p.ModelName.Equals("SlaRisk", StringComparison.OrdinalIgnoreCase));
            if (pipeline == null)
                return NotFound(new { Message = "Pipeline 'SlaRisk' not found." });

            var dataProvider = HttpContext.RequestServices.GetRequiredService<SmartTickets.ML.Hosting.ITrainingDataProvider>();
            var mlContext = HttpContext.RequestServices.GetRequiredService<MLContext>();
            var datasetQuality = HttpContext.RequestServices.GetRequiredService<SmartTickets.ML.Training.Quality.IDatasetQualityService>();
            var mlOptions = HttpContext.RequestServices.GetRequiredService<IOptions<SmartTickets.ML.Configuration.MlOptions>>();

            // Build IDataView using exact training provider (canonical closed tickets)
            var dataView = await dataProvider.LoadTrainingDataAsync(pipeline, mlContext, ct).ConfigureAwait(false);

            // Mode: allow computing fingerprint on full canonical dataset (default) or on the training partition used by TrainerService.
            // Query params: ?mode=train&validationFraction=0.10&finalTestFraction=0.10 to reproduce the current development split.
            var query = HttpContext.Request.Query;
            var mode = query.ContainsKey("mode") ? query["mode"].ToString() : "full";
            double validationFraction = mlOptions.Value.ValidationFraction;
            double finalTestFraction = mlOptions.Value.FinalTestFraction;
            if (query.ContainsKey("validationFraction") && double.TryParse(query["validationFraction"].ToString(), out var vf))
                validationFraction = vf;
            if (query.ContainsKey("finalTestFraction") && double.TryParse(query["finalTestFraction"].ToString(), out var ftf))
                finalTestFraction = ftf;

            DatasetQualityReport report;
            List<SmartTickets.ML.Data.Models.SlaRiskData> rows = mlContext.Data.CreateEnumerable<SmartTickets.ML.Data.Models.SlaRiskData>(dataView, reuseRowObject: false).ToList();
            DateTime? minDate = null, maxDate = null;
            if (rows.Count > 0)
            {
                minDate = rows.Min(r => r.DateCreation);
                maxDate = rows.Max(r => r.DateCreation);
            }

            if (string.Equals(mode, "train", StringComparison.OrdinalIgnoreCase))
            {
                var split = TrainingSplitHelper.ComputeChronologicalThreeWaySplit(rows, validationFraction, finalTestFraction);
                var trainRows = split.Train;
                if (trainRows.Count <= 0)
                    return BadRequest(new { Message = "Dataset too small for chronological three-way split with provided fractions." });

                // Persist per-row hashes for the reproduced train partition (development-only diagnostic)
                try
                {
                    var rowHashes = new System.Collections.Generic.List<object>();
                    var jsonOptions = new System.Text.Json.JsonSerializerOptions { WriteIndented = false };
                    using (var sha = System.Security.Cryptography.SHA256.Create())
                    {
                        for (int i = 0; i < trainRows.Count; i++)
                        {
                            var row = trainRows[i];
                            var rowJson = System.Text.Json.JsonSerializer.Serialize(row, jsonOptions);
                            var bytes = System.Text.Encoding.UTF8.GetBytes(rowJson);
                            var hash = sha.ComputeHash(bytes);
                            var hashHex = BitConverter.ToString(hash).Replace("-", string.Empty);
                            var preview = rowJson.Length > 300 ? rowJson.Substring(0, 300) + "..." : rowJson;
                            rowHashes.Add(new { Index = i, Hash = hashHex, Preview = preview });
                        }
                    }
                    var rowsFileName = Path.Combine(mlOptions.Value.ReportsPath ?? "artifacts/training/reports", $"SlaRisk_ReproducedTrainRows_{DateTime.UtcNow:yyyyMMdd_HHmmss}.json");
                    await System.IO.File.WriteAllTextAsync(rowsFileName, System.Text.Json.JsonSerializer.Serialize(rowHashes, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }), ct).ConfigureAwait(false);
                }
                catch
                {
                    // diagnostic only; swallow exceptions to not block main analysis
                }

                // Load trainRows into an IDataView
                var loadMethods = typeof(Microsoft.ML.DataOperationsCatalog).GetMethods().Where(m => m.Name == "LoadFromEnumerable" && m.IsGenericMethod).ToList();
                MethodInfo? selectedLoad = null;
                foreach (var m in loadMethods)
                {
                    var parameters = m.GetParameters();
                    if (parameters.Length >= 1 && parameters[0].ParameterType.IsGenericType && parameters[0].ParameterType.GetGenericTypeDefinition() == typeof(IEnumerable<>))
                    {
                        selectedLoad = m;
                        break;
                    }
                }
                if (selectedLoad == null)
                    throw new InvalidOperationException("No suitable LoadFromEnumerable overload found.");

                var genericLoad = selectedLoad.MakeGenericMethod(typeof(SmartTickets.ML.Data.Models.SlaRiskData));
                var args = new object?[] { trainRows, null };
                var trainDataView = (IDataView)genericLoad.Invoke(mlContext.Data, args)!;

                report = await datasetQuality.AnalyzeAsync(trainDataView, "SlaRisk", typeof(SmartTickets.ML.Data.Models.SlaRiskData), cancellationToken: ct).ConfigureAwait(false);
            }
            else
            {
                // Persist per-row hashes for the full canonical dataset (development-only diagnostic)
                try
                {
                    var rowHashes = new System.Collections.Generic.List<object>();
                    var jsonOptions = new System.Text.Json.JsonSerializerOptions { WriteIndented = false };
                    using (var sha = System.Security.Cryptography.SHA256.Create())
                    {
                        for (int i = 0; i < rows.Count; i++)
                        {
                            var row = rows[i];
                            var rowJson = System.Text.Json.JsonSerializer.Serialize(row, jsonOptions);
                            var bytes = System.Text.Encoding.UTF8.GetBytes(rowJson);
                            var hash = sha.ComputeHash(bytes);
                            var hashHex = BitConverter.ToString(hash).Replace("-", string.Empty);
                            var preview = rowJson.Length > 300 ? rowJson.Substring(0, 300) + "..." : rowJson;
                            rowHashes.Add(new { Index = i, Hash = hashHex, Preview = preview });
                        }
                    }
                    var rowsFileName = Path.Combine(mlOptions.Value.ReportsPath ?? "artifacts/training/reports", $"SlaRisk_FullDatasetRows_{DateTime.UtcNow:yyyyMMdd_HHmmss}.json");
                    await System.IO.File.WriteAllTextAsync(rowsFileName, System.Text.Json.JsonSerializer.Serialize(rowHashes, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }), ct).ConfigureAwait(false);
                }
                catch
                {
                    // diagnostic only; swallow exceptions to not block main analysis
                }

                report = await datasetQuality.AnalyzeAsync(dataView, "SlaRisk", typeof(SmartTickets.ML.Data.Models.SlaRiskData), cancellationToken: ct).ConfigureAwait(false);
            }

            var reportsPath = mlOptions.Value.ReportsPath ?? "artifacts/training/reports";
            Directory.CreateDirectory(reportsPath);
            var fileName = Path.Combine(reportsPath, $"SlaRisk_CurrentDatasetQuality_{DateTime.UtcNow:yyyyMMdd_HHmmss}.json");
            await System.IO.File.WriteAllTextAsync(fileName, System.Text.Json.JsonSerializer.Serialize(report, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }), ct).ConfigureAwait(false);

            var result = new
            {
                CurrentFingerprint = report.DatasetFingerprint,
                SampleCount = report.SampleCount,
                PositiveRate = report.PositiveLabelRatio,
                DateRange = minDate.HasValue && maxDate.HasValue ? new { Min = minDate.Value, Max = maxDate.Value } : null,
                ReportPath = fileName,
                Mode = mode,
                ValidationFractionUsed = validationFraction,
                FinalTestFractionUsed = finalTestFraction
            };

            return Ok(result);
        }

        [HttpPost("slarisk/temporal-audit")]
        public async Task<IActionResult> SlaRiskTemporalAudit(CancellationToken ct)
        {
            // Development-only protection
            var env = HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>();
            if (!env.IsDevelopment())
                return NotFound();

            var pipelines = HttpContext.RequestServices.GetRequiredService<System.Collections.Generic.IEnumerable<SmartTickets.ML.Training.Pipelines.ITrainingPipeline>>();
            var pipeline = pipelines.FirstOrDefault(p => p.ModelName.Equals("SlaRisk", StringComparison.OrdinalIgnoreCase));
            if (pipeline == null)
                return NotFound(new { Message = "Pipeline 'SlaRisk' not found." });

            var dataProvider = HttpContext.RequestServices.GetRequiredService<SmartTickets.ML.Hosting.ITrainingDataProvider>();
            var mlContext = HttpContext.RequestServices.GetRequiredService<MLContext>();
            var predictionPool = HttpContext.RequestServices.GetRequiredService<Microsoft.Extensions.ML.PredictionEnginePool<SmartTickets.ML.Data.Models.SlaRiskData, SmartTickets.ML.Predictions.SlaRiskPrediction>>();
            var mlOptions = HttpContext.RequestServices.GetRequiredService<IOptions<SmartTickets.ML.Configuration.MlOptions>>();

            // Build IDataView using exact training provider (canonical population: DateFermeture != null)
            var dataView = await dataProvider.LoadTrainingDataAsync(pipeline, mlContext, ct).ConfigureAwait(false);
            var rows = mlContext.Data.CreateEnumerable<SmartTickets.ML.Data.Models.SlaRiskData>(dataView, reuseRowObject: false).ToList();
            if (rows.Count == 0)
                return BadRequest(new { Message = "No rows in SlaRisk training population (DateFermeture != null)." });

            // Sort by DateCreation to enforce chronology
            var ordered = rows.OrderBy(r => r.DateCreation).ToList();
            var total = ordered.Count;

            // Use validation size consistent with historical runs when possible
            int requestedValSize = 904; // historical validation size used in previous reports
            int valSize = Math.Min(requestedValSize, Math.Max(10, (int)Math.Floor(total * 0.15)));

            // Compute three validation window starts (25%, 45%, 65% positions)
            var s1 = (int)Math.Floor(total * 0.25);
            var s2 = (int)Math.Floor(total * 0.45);
            var s3 = (int)Math.Floor(total * 0.65);
            var starts = new System.Collections.Generic.List<int> { s1, s2, s3 };

            // Ensure each start + valSize <= total, shift earlier if needed
            for (int i = 0; i < starts.Count; i++)
            {
                if (starts[i] + valSize > total)
                {
                    starts[i] = Math.Max(0, total - valSize - 1);
                }
            }

            var foldResults = new System.Collections.Generic.List<object>();
            var f2List = new System.Collections.Generic.List<double>();
            var recallList = new System.Collections.Generic.List<double>();

            foreach (var start in starts)
            {
                if (start <= 0 || start >= total - 1)
                {
                    foldResults.Add(new { StartIndex = start, Message = "Invalid start index for fold" });
                    continue;
                }

                int trainCount = start;
                int validationCount = Math.Min(valSize, total - start);
                var trainSet = ordered.Take(trainCount).ToList();
                var validSet = ordered.Skip(start).Take(validationCount).ToList();

                // Gather predictions for validation set using the existing model (no retrain)
                var records = new System.Collections.Generic.List<EvalRow>(validationCount);
                foreach (var r in validSet)
                {
                    // Predict using SlaRiskData as input
                    SmartTickets.ML.Predictions.SlaRiskPrediction pred;
                    try
                    {
                        pred = predictionPool.Predict("SlaRisk", r);
                    }
                    catch (Exception)
                    {
                        // If prediction fails for a row, skip it but continue
                        continue;
                    }

                    records.Add(new EvalRow
                    {
                        Label = r.SlaDepasse,
                        PredictedLabel = pred.SlaDepasse,
                        Probability = pred.ProbabiliteDepassement,
                        Score = pred.Score,
                        DateCreation = r.DateCreation
                    });
                }

                if (records.Count == 0)
                {
                    foldResults.Add(new { StartIndex = start, TrainCount = trainCount, ValidationCount = 0, Message = "No predictions produced for validation set" });
                    continue;
                }

                var evalDv = mlContext.Data.LoadFromEnumerable(records);
                var metrics = mlContext.BinaryClassification.Evaluate(evalDv, labelColumnName: "Label", scoreColumnName: "Score", predictedLabelColumnName: "PredictedLabel");

                // Brier score
                double brier = records.Average(r => Math.Pow((double)r.Probability - (r.Label ? 1.0 : 0.0), 2));

                int tp = records.Count(r => r.Label && r.PredictedLabel);
                int tn = records.Count(r => !r.Label && !r.PredictedLabel);
                int fp = records.Count(r => !r.Label && r.PredictedLabel);
                int fn = records.Count(r => r.Label && !r.PredictedLabel);

                double precision = metrics.PositivePrecision; // fallback to metrics
                double recall = metrics.PositiveRecall;
                double f1 = metrics.F1Score;
                double f2 = (precision + recall) == 0 ? 0.0 : (5 * precision * recall) / (4 * precision + recall); // F2
                double alertRate = (double)records.Count(r => r.PredictedLabel) / records.Count;

                foldResults.Add(new
                {
                    StartIndex = start,
                    StartDate = validSet.First().DateCreation,
                    EndDate = validSet.Last().DateCreation,
                    TrainCount = trainCount,
                    ValidationCount = records.Count,
                    PositiveCount = records.Count(r => (bool)r.Label),
                    PositiveRate = records.Count(r => (bool)r.Label) / (double)records.Count,
                    AUC = metrics.AreaUnderRocCurve,
                    PRAUC = metrics.AreaUnderPrecisionRecallCurve,
                    Brier = brier,
                    Precision = precision,
                    Recall = recall,
                    F1 = f1,
                    F2 = f2,
                    TP = tp,
                    FP = fp,
                    TN = tn,
                    FN = fn,
                    AlertRate = alertRate
                });

                f2List.Add(f2);
                recallList.Add(recall);
            }

            // Stability decision rules
            var anyInvalid = foldResults.Any(fr => fr is System.Collections.Generic.Dictionary<string, object> || (fr as dynamic)?.ValidationCount == 0);
            // If any fold has fewer than 5 positives, mark invalid
            var positiveCounts = foldResults.Select(fr => ((dynamic)fr).PositiveCount).Where(pc => pc != null).Select(pc => (int)pc).ToList();
            if (positiveCounts.Any(pc => pc < 5))
            {
                var resultObjInvalid = new
                {
                    Verdict = "TEMPORAL_VALIDATION_INVALID",
                    TotalPopulation = total,
                    ValSize = valSize,
                    FoldBoundaries = foldResults,
                    CanonicalPopulationUsed = true,
                    PreviousTemporalAuditComparable = false
                };

                return Ok(resultObjInvalid);
            }

            // Compute mean/std of F2 and recall
            double f2Mean = f2List.Count > 0 ? f2List.Average() : 0.0;
            double f2Std = f2List.Count > 1 ? Math.Sqrt(f2List.Sum(v => Math.Pow(v - f2Mean, 2)) / (f2List.Count - 1)) : 0.0;
            double recallMean = recallList.Count > 0 ? recallList.Average() : 0.0;

            // Conservative stability rule:
            // - if F2 std <= 0.15 AND mean recall >= 0.5 => ROBUST
            // - else => UNSTABLE
            string finalVerdict = (f2Std <= 0.15 && recallMean >= 0.5) ? "TEMPORAL_ROBUST" : "TEMPORAL_UNSTABLE";

            var resultObj = new
            {
                Verdict = finalVerdict,
                TotalPopulation = total,
                ValSize = valSize,
                FoldBoundaries = foldResults,
                F2Mean = f2Mean,
                F2Std = f2Std,
                RecallMean = recallMean,
                CanonicalPopulationUsed = true,
                PreviousTemporalAuditComparable = false
            };

            return Ok(resultObj);
        }

        [HttpPost("slarisk/prob-distributions")]
        public async Task<IActionResult> SlaRiskProbabilityDistributions(CancellationToken ct)
        {
            var env = HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>();
            if (!env.IsDevelopment())
                return NotFound();

            var pipelines = HttpContext.RequestServices.GetRequiredService<System.Collections.Generic.IEnumerable<SmartTickets.ML.Training.Pipelines.ITrainingPipeline>>();
            var pipeline = pipelines.FirstOrDefault(p => p.ModelName.Equals("SlaRisk", StringComparison.OrdinalIgnoreCase));
            if (pipeline == null)
                return NotFound(new { Message = "Pipeline 'SlaRisk' not found." });

            var dataProvider = HttpContext.RequestServices.GetRequiredService<SmartTickets.ML.Hosting.ITrainingDataProvider>();
            var mlContext = HttpContext.RequestServices.GetRequiredService<MLContext>();
            var predictionPool = HttpContext.RequestServices.GetRequiredService<Microsoft.Extensions.ML.PredictionEnginePool<SmartTickets.ML.Data.Models.SlaRiskData, SmartTickets.ML.Predictions.SlaRiskPrediction>>();
            var mlOptions = HttpContext.RequestServices.GetRequiredService<IOptions<SmartTickets.ML.Configuration.MlOptions>>();

            // Load canonical dataset
            var dataView = await dataProvider.LoadTrainingDataAsync(pipeline, mlContext, ct).ConfigureAwait(false);
            var rows = mlContext.Data.CreateEnumerable<SmartTickets.ML.Data.Models.SlaRiskData>(dataView, reuseRowObject: false).ToList();
            if (rows.Count == 0) return BadRequest(new { Message = "No rows in SlaRisk training population (DateFermeture != null)." });

            var ordered = rows.OrderBy(r => r.DateCreation).ToList();
            var total = ordered.Count;

            // Chronological three-way development split: train / validation / final test.
            var split = TrainingSplitHelper.ComputeChronologicalThreeWaySplit(
                ordered,
                mlOptions.Value.ValidationFraction,
                mlOptions.Value.FinalTestFraction);
            var trainRows = split.Train;
            var validationRows = split.Validation;
            var finalTestRows = split.FinalTest;

            // Validation folds (same as temporal-audit) - keep them separate
            int requestedValSize = 904;
            int valSize = Math.Min(requestedValSize, Math.Max(10, (int)Math.Floor(total * 0.15)));
            var s1 = (int)Math.Floor(total * 0.25);
            var s2 = (int)Math.Floor(total * 0.45);
            var s3 = (int)Math.Floor(total * 0.65);
            var starts = new System.Collections.Generic.List<int> { s1, s2, s3 };
            for (int i = 0; i < starts.Count; i++) if (starts[i] + valSize > total) starts[i] = Math.Max(0, total - valSize - 1);

            // Helper to predict and compute stats
            object ComputeStats(System.Collections.Generic.List<SmartTickets.ML.Data.Models.SlaRiskData> set)
            {
                var probs = new System.Collections.Generic.List<(bool Label, float Prob)>();
                foreach (var r in set)
                {
                    SmartTickets.ML.Predictions.SlaRiskPrediction pred;
                    try { pred = predictionPool.Predict("SlaRisk", r); }
                    catch { continue; }
                    probs.Add((Label: r.SlaDepasse, Prob: pred.ProbabiliteDepassement));
                }

                if (probs.Count == 0) return new { Count = 0 };

                var all = probs.Select(p => (double)p.Prob).OrderBy(x => x).ToArray();
                double mean = all.Average();
                double std = Math.Sqrt(all.Select(x => Math.Pow(x - mean, 2)).Sum() / (all.Length > 1 ? all.Length - 1 : 1));
                double min = all.First();
                double max = all.Last();
                double p1 = Percentile(all, 1);
                double p5 = Percentile(all, 5);
                double p10 = Percentile(all, 10);
                double median = Percentile(all, 50);
                double p90 = Percentile(all, 90);
                double p95 = Percentile(all, 95);
                double p99 = Percentile(all, 99);

                var positives = probs.Where(x => x.Label).Select(x => (double)x.Prob).OrderBy(x => x).ToArray();
                var negatives = probs.Where(x => !x.Label).Select(x => (double)x.Prob).OrderBy(x => x).ToArray();

                object BuildSubsetStats(double[] arr)
                {
                    if (arr == null || arr.Length == 0) return new { Count = 0 };
                    return new
                    {
                        Count = arr.Length,
                        Min = arr.First(),
                        P1 = Percentile(arr, 1),
                        P5 = Percentile(arr, 5),
                        P10 = Percentile(arr, 10),
                        Median = Percentile(arr, 50),
                        P90 = Percentile(arr, 90),
                        P95 = Percentile(arr, 95),
                        P99 = Percentile(arr, 99),
                        Max = arr.Last(),
                        Mean = arr.Average(),
                        Std = arr.Length > 1 ? Math.Sqrt(arr.Select(x => Math.Pow(x - arr.Average(), 2)).Sum() / (arr.Length - 1)) : 0.0
                    };
                }

                return new
                {
                    Count = probs.Count,
                    PositiveCount = probs.Count(p => p.Label),
                    PositiveRate = probs.Count(p => p.Label) / (double)probs.Count,
                    Min = min,
                    P1 = p1,
                    P5 = p5,
                    P10 = p10,
                    Median = median,
                    P90 = p90,
                    P95 = p95,
                    P99 = p99,
                    Max = max,
                    Mean = mean,
                    Std = std,
                    Positives = BuildSubsetStats(positives),
                    Negatives = BuildSubsetStats(negatives)
                };
            }

            // Compute for train / validation / final test
            var trainStats = ComputeStats(trainRows);
            var validationStats = ComputeStats(validationRows);
            var finalTestStats = ComputeStats(finalTestRows);

            // Compute for each validation fold separately
            var foldStats = new System.Collections.Generic.List<object>();
            foreach (var start in starts)
            {
                var valid = ordered.Skip(start).Take(valSize).ToList();
                foldStats.Add(new { StartIndex = start, Stats = ComputeStats(valid) });
            }

            var result = new
            {
                TotalPopulation = total,
                TrainCount = trainRows.Count,
                ValidationCount = validationRows.Count,
                FinalTestCount = finalTestRows.Count,
                Train = trainStats,
                Validation = validationStats,
                FinalTest = finalTestStats,
                ValidationFolds = foldStats,
                CanonicalPopulationUsed = true
            };

            return Ok(result);

            static double Percentile(double[] seq, double p)
            {
                if (seq == null || seq.Length == 0) return double.NaN;
                if (p <= 0) return seq.First();
                if (p >= 100) return seq.Last();
                double rank = (p / 100.0) * (seq.Length - 1);
                int lower = (int)Math.Floor(rank);
                int upper = (int)Math.Ceiling(rank);
                if (lower == upper) return seq[lower];
                double weight = rank - lower;
                return seq[lower] * (1 - weight) + seq[upper] * weight;
            }
        }
    }
}
