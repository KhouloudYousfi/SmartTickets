using SmartTickets.ML.Training.Evaluation;
using Xunit;

namespace SmartTickets.Tests.ML;

public sealed class StatisticalEvaluationTests
{
    [Fact]
    public void Aggregate_ComputesMeanAndConfidenceInterval()
    {
        var evaluations = new[]
        {
            new ModelEvaluationResult { Rsquared = 0.80, Mae = 10 },
            new ModelEvaluationResult { Rsquared = 0.82, Mae = 12 },
            new ModelEvaluationResult { Rsquared = 0.81, Mae = 11 }
        };

        var result = StatisticalEvaluation.Aggregate(evaluations, new[] { 42, 43, 44 });

        Assert.Equal(3, result.Repetitions);
        Assert.Equal(0.81, result.Metrics["Rsquared"].Mean, 6);
        Assert.True(result.Metrics["Rsquared"].ConfidenceInterval95Lower <
                    result.Metrics["Rsquared"].Mean);
        Assert.True(result.IsStable);
        Assert.Equal("SINGLE_MODEL_REPEATED_EVALUATION", result.StatisticalEvaluationMode);
    }

    [Fact]
    public void Aggregate_SingleEvaluation_IsNotPresentedAsRepeatedValidationStability()
    {
        var evaluations = new[]
        {
            new ModelEvaluationResult { Rsquared = 0.81, Mae = 11 }
        };

        var result = StatisticalEvaluation.Aggregate(evaluations, new[] { 42 });

        Assert.Equal(1, result.Repetitions);
        Assert.False(result.IsStable);
        Assert.Equal("SINGLE_MODEL_SINGLE_VALIDATION", result.StatisticalEvaluationMode);
    }

    [Fact]
    public void Aggregate_MarksExcessiveDispersionAsUnstable()
    {
        var evaluations = new[]
        {
            new ModelEvaluationResult { Rsquared = 0.10 },
            new ModelEvaluationResult { Rsquared = 0.90 }
        };

        var result = StatisticalEvaluation.Aggregate(evaluations, new[] { 1, 2 });

        Assert.False(result.IsStable);
        Assert.True(result.MaximumRelativeStandardDeviation > 0.10);
    }

    [Fact]
    public void Aggregate_RejectsNonFiniteMetrics()
    {
        var evaluations = new[]
        {
            new ModelEvaluationResult { Rms = double.NaN }
        };

        Assert.Throws<ArgumentException>(() =>
            StatisticalEvaluation.Aggregate(evaluations, new[] { 42 }));
    }
}
