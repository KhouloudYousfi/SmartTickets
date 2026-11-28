namespace SmartTickets.ML.Training.Evaluation;

public readonly record struct ThresholdCalibrationSample(bool Label, float Probability);

public sealed record SlaRiskThresholdCalibrationResult(
    double Threshold,
    double F2,
    double Recall,
    string Dataset,
    double GridMinimum,
    double GridMaximum,
    double GridStep);

public static class SlaRiskThresholdCalibration
{
    public const double GridMinimum = 0.01;
    public const double GridMaximum = 0.50;
    public const double GridStep = 0.01;

    public static SlaRiskThresholdCalibrationResult CalibrateValidationOnly(
        IEnumerable<ThresholdCalibrationSample> validationSamples)
    {
        ArgumentNullException.ThrowIfNull(validationSamples);

        var samples = validationSamples.ToArray();
        if (samples.Length == 0)
            throw new ArgumentException("Validation samples are required for threshold calibration.", nameof(validationSamples));

        if (samples.Any(s => !float.IsFinite(s.Probability) || s.Probability is < 0f or > 1f))
            throw new ArgumentException("Validation probabilities must be finite values in [0,1].", nameof(validationSamples));

        SlaRiskThresholdCalibrationResult? best = null;
        for (var index = 1; index <= 50; index++)
        {
            var threshold = index / 100d;
            var confusion = samples.Aggregate(
                (TruePositive: 0, FalsePositive: 0, FalseNegative: 0),
                (state, sample) =>
                {
                    var predictedPositive = sample.Probability >= threshold;
                    return (
                        state.TruePositive + (predictedPositive && sample.Label ? 1 : 0),
                        state.FalsePositive + (predictedPositive && !sample.Label ? 1 : 0),
                        state.FalseNegative + (!predictedPositive && sample.Label ? 1 : 0));
                });

            var precision = confusion.TruePositive + confusion.FalsePositive == 0
                ? 0d
                : (double)confusion.TruePositive / (confusion.TruePositive + confusion.FalsePositive);
            var recall = confusion.TruePositive + confusion.FalseNegative == 0
                ? 0d
                : (double)confusion.TruePositive / (confusion.TruePositive + confusion.FalseNegative);
            var f2 = precision + recall == 0d
                ? 0d
                : 5d * precision * recall / (4d * precision + recall);

            var candidate = new SlaRiskThresholdCalibrationResult(
                threshold,
                f2,
                recall,
                "Validation",
                GridMinimum,
                GridMaximum,
                GridStep);

            // Deterministic tie-break: lower threshold after F2 and Recall.
            if (best is null
                || candidate.F2 > best.F2
                || candidate.F2 == best.F2 && candidate.Recall > best.Recall
                || candidate.F2 == best.F2 && candidate.Recall == best.Recall && candidate.Threshold < best.Threshold)
            {
                best = candidate;
            }
        }

        return best!;
    }
}
