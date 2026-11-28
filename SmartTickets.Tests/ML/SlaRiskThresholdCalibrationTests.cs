using SmartTickets.ML.Training.Evaluation;
using SmartTickets.ML.Training;

namespace SmartTickets.Tests.ML;

public sealed class SlaRiskThresholdCalibrationTests
{
    [Fact]
    public void CalibrateValidationOnly_UsesExactGridAndRecordsProtocol()
    {
        var result = SlaRiskThresholdCalibration.CalibrateValidationOnly(
        [
            new ThresholdCalibrationSample(true, 0.49f),
            new ThresholdCalibrationSample(true, 0.40f),
            new ThresholdCalibrationSample(false, 0.20f),
            new ThresholdCalibrationSample(false, 0.10f)
        ]);

        Assert.Equal("Validation", result.Dataset);
        Assert.Equal(0.01, result.GridMinimum);
        Assert.Equal(0.50, result.GridMaximum);
        Assert.Equal(0.01, result.GridStep);
        Assert.InRange(result.Threshold, 0.01, 0.50);
        Assert.Equal(result.Threshold * 100, Math.Round(result.Threshold * 100));
    }

    [Fact]
    public void CalibrateValidationOnly_UsesF2ThenRecallThenLowestThreshold()
    {
        var result = SlaRiskThresholdCalibration.CalibrateValidationOnly(
        [
            new ThresholdCalibrationSample(true, 0.20f),
            new ThresholdCalibrationSample(false, 0.20f),
            new ThresholdCalibrationSample(false, 0.10f)
        ]);

        Assert.Equal(0.11, result.Threshold);
        Assert.Equal(1d, result.Recall);
    }

    [Fact]
    public void CalibrateValidationOnly_RejectsEmptyOrInvalidValidationData()
    {
        Assert.Throws<ArgumentException>(() =>
            SlaRiskThresholdCalibration.CalibrateValidationOnly([]));

        Assert.Throws<ArgumentException>(() =>
            SlaRiskThresholdCalibration.CalibrateValidationOnly(
            [new ThresholdCalibrationSample(true, 1.1f)]));
    }

    [Fact]
    public void TrainingSplitCounts_ReconcileFromOneComputedSource()
    {
        var counts = TrainingSplitCounts.Create(5980, 0.10, 0.10);

        Assert.Equal(4784, counts.TrainSamples);
        Assert.Equal(598, counts.ValidationSamples);
        Assert.Equal(598, counts.FinalTestSamples);
        Assert.Equal(counts.TotalSamples,
            counts.TrainSamples + counts.ValidationSamples + counts.FinalTestSamples);
    }
}
