using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Interfaces;

namespace SmartTickets.ML.Hosting;

/// <summary>
/// Vérifie la santé et la disponibilité des modèles de Machine Learning actifs.
/// Modeles actifs : SlaRisk, Satisfaction.
/// Modeles retires : Resolution, Anomaly (supprimes du runtime Phase 2A/2B).
/// Implémente l'interface IHealthCheck d'ASP.NET Core.
/// </summary>
public class MlHealthCheck : IHealthCheck
{
    private readonly IModelProvider _modelProvider;
    private readonly MlOptions _options;

    public MlHealthCheck(IModelProvider modelProvider, IOptions<MlOptions> options)
    {
        _modelProvider = modelProvider ?? throw new ArgumentNullException(nameof(modelProvider));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
    }

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var modelNames = new[] { "SlaRisk", "Satisfaction" };
        var unavailableModels = new List<string>();
        var staleModels = new List<string>();
        var qualityIssues = new List<string>();
        var data = new Dictionary<string, object>();

        foreach (var modelName in modelNames)
        {
            var isAvailable = _modelProvider.IsModelAvailable(modelName);
            data.Add(modelName, isAvailable ? "Available" : "Unavailable");

            if (!isAvailable)
            {
                unavailableModels.Add(modelName);
            }
            else
            {
                var metadata = _modelProvider.GetMetadata(modelName);
                if (metadata != null)
                {
                    var effectiveTrainingDate = metadata.TrainedOn ?? metadata.Report?.GeneratedAt;
                    data.Add($"{modelName}_Version", metadata.Version);
                    data.Add($"{modelName}_LastTrained", effectiveTrainingDate?.ToString("o") ?? "N/A");
                    var isStale = effectiveTrainingDate is not null &&
                                  effectiveTrainingDate.Value < DateTime.UtcNow.AddDays(-_options.HealthCheckMaxModelAgeDays);
                    data.Add($"{modelName}_Stale", isStale);
                    if (isStale)
                    {
                        staleModels.Add(modelName);
                    }
                    if (metadata.Report?.DatasetQuality?.BlockingIssues.Count > 0)
                    {
                        qualityIssues.Add($"{modelName}: dataset bloqué");
                    }
                    if (metadata.Report?.StatisticalEvaluation?.IsStable == false)
                    {
                        qualityIssues.Add($"{modelName}: évaluation instable");
                    }
                    if (metadata.Report?.BinaryMetrics?.BrierScore is not null &&
                        !double.IsFinite(metadata.Report.BinaryMetrics.BrierScore.Value))
                    {
                        qualityIssues.Add($"{modelName}: calibration invalide");
                    }
                }
            }
        }

        if (unavailableModels.Count == 0 && staleModels.Count == 0 && qualityIssues.Count == 0)
        {
            return Task.FromResult(HealthCheckResult.Healthy(
                "All ML models are loaded and available.",
                data: data));
        }

        if (unavailableModels.Count == modelNames.Length)
        {
            return Task.FromResult(HealthCheckResult.Unhealthy(
                "All ML models are unavailable.",
                data: data));
        }

        var reasons = new List<string>();
        if (unavailableModels.Count > 0)
        {
            reasons.Add($"indisponibles: {string.Join(", ", unavailableModels)}");
        }
        if (staleModels.Count > 0)
        {
            reasons.Add($"obsolètes: {string.Join(", ", staleModels)}");
        }
        if (qualityIssues.Count > 0)
        {
            reasons.Add($"qualité à corriger: {string.Join(", ", qualityIssues)}");
        }

        return Task.FromResult(HealthCheckResult.Degraded(
            $"Qualité ML dégradée ({string.Join("; ", reasons)}).",
            data: data));
    }
}
