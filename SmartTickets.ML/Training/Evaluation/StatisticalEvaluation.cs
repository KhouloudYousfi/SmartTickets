namespace SmartTickets.ML.Training.Evaluation;

/// <summary>
/// Résumé statistique d'une évaluation répétée sur des seeds indépendantes.
/// </summary>
public sealed record StatisticalEvaluationReport
{
    public int Repetitions { get; init; }
    public int[] Seeds { get; init; } = Array.Empty<int>();
    public Dictionary<string, MetricStatistics> Metrics { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public bool IsStable { get; init; }
    public double MaximumRelativeStandardDeviation { get; init; }
    public string StatisticalEvaluationMode { get; init; } = "SINGLE_MODEL_SINGLE_VALIDATION";
}

public sealed record MetricStatistics
{
    public double Mean { get; init; }
    public double StandardDeviation { get; init; }
    public double ConfidenceInterval95Lower { get; init; }
    public double ConfidenceInterval95Upper { get; init; }
}

/// <summary>
/// Agrège uniquement des métriques finies et refuse les séries invalides.
/// Les intervalles utilisent l'approximation normale 95 %, suffisante pour
/// les séries de répétitions de validation et explicitement exposée au client.
/// </summary>
public static class StatisticalEvaluation
{
    public static StatisticalEvaluationReport Aggregate(
        IReadOnlyList<ModelEvaluationResult> evaluations,
        IReadOnlyList<int> seeds,
        double maximumRelativeStandardDeviation = 0.10)
    {
        ArgumentNullException.ThrowIfNull(evaluations);
        ArgumentNullException.ThrowIfNull(seeds);
        if (evaluations.Count == 0 || evaluations.Count != seeds.Count)
            throw new ArgumentException("Les évaluations et les seeds doivent être non vides et de même taille.");
        if (maximumRelativeStandardDeviation <= 0)
            throw new ArgumentOutOfRangeException(nameof(maximumRelativeStandardDeviation));

        var series = new Dictionary<string, IReadOnlyList<double>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Rms"] = evaluations.Select(x => x.Rms).Where(x => x.HasValue).Select(x => x!.Value).ToArray(),
            ["Mae"] = evaluations.Select(x => x.Mae).Where(x => x.HasValue).Select(x => x!.Value).ToArray(),
            ["Rsquared"] = evaluations.Select(x => x.Rsquared).Where(x => x.HasValue).Select(x => x!.Value).ToArray(),
            ["Auc"] = evaluations.Select(x => x.Auc).Where(x => x.HasValue).Select(x => x!.Value).ToArray(),
            ["AuPrc"] = evaluations.Select(x => x.AuPrc).Where(x => x.HasValue).Select(x => x!.Value).ToArray(),
            ["F1Score"] = evaluations.Select(x => x.F1Score).Where(x => x.HasValue).Select(x => x!.Value).ToArray(),
            ["PositiveRecall"] = evaluations.Select(x => x.PositiveRecall).Where(x => x.HasValue).Select(x => x!.Value).ToArray(),
            ["BrierScore"] = evaluations.Select(x => x.BrierScore).Where(x => x.HasValue).Select(x => x!.Value).ToArray(),
            ["MeanReconstructionError"] = evaluations.Select(x => x.MeanReconstructionError).Where(x => x.HasValue).Select(x => x!.Value).ToArray()
        };

        var metrics = new Dictionary<string, MetricStatistics>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, values) in series)
        {
            if (values.Count == 0)
                continue;
            if (values.Any(value => !double.IsFinite(value)))
                throw new ArgumentException($"La métrique {name} contient une valeur non finie.");
            metrics[name] = Calculate(values);
        }

        var relativeStd = metrics.Values
            .Where(x => Math.Abs(x.Mean) > double.Epsilon)
            .Select(x => x.StandardDeviation / Math.Abs(x.Mean))
            .DefaultIfEmpty(0)
            .Max();

        var evaluationMode = evaluations.Count > 1
            ? "SINGLE_MODEL_REPEATED_EVALUATION"
            : "SINGLE_MODEL_SINGLE_VALIDATION";

        return new StatisticalEvaluationReport
        {
            Repetitions = evaluations.Count,
            Seeds = seeds.ToArray(),
            Metrics = metrics,
            MaximumRelativeStandardDeviation = relativeStd,
            IsStable = evaluations.Count > 1 && relativeStd <= maximumRelativeStandardDeviation,
            StatisticalEvaluationMode = evaluationMode
        };
    }

    private static MetricStatistics Calculate(IReadOnlyList<double> values)
    {
        var mean = values.Average();
        var variance = values.Count == 1
            ? 0
            : values.Sum(value => Math.Pow(value - mean, 2)) / (values.Count - 1);
        var standardDeviation = Math.Sqrt(variance);
        var margin = 1.96 * standardDeviation / Math.Sqrt(values.Count);
        return new MetricStatistics
        {
            Mean = mean,
            StandardDeviation = standardDeviation,
            ConfidenceInterval95Lower = mean - margin,
            ConfidenceInterval95Upper = mean + margin
        };
    }
}
