using SmartTickets.ML.DTOs;

namespace SmartTickets.Tests.ML;

public sealed class SatisfactionLevelClassifierTests
{
    [Theory]
    [InlineData(1f, NiveauSatisfaction.TresInsatisfait)]
    [InlineData(1.99f, NiveauSatisfaction.TresInsatisfait)]
    [InlineData(2f, NiveauSatisfaction.Insatisfait)]
    [InlineData(2.99f, NiveauSatisfaction.Insatisfait)]
    [InlineData(3f, NiveauSatisfaction.Neutre)]
    [InlineData(3.99f, NiveauSatisfaction.Neutre)]
    [InlineData(4f, NiveauSatisfaction.Satisfait)]
    [InlineData(4.99f, NiveauSatisfaction.Satisfait)]
    [InlineData(5f, NiveauSatisfaction.TresSatisfait)]
    public void Classify_UsesUnroundedScoreThresholds(float score, NiveauSatisfaction expected)
    {
        Assert.Equal(expected, SatisfactionLevelClassifier.Classify(score));
    }

    [Theory]
    [InlineData(1f, "Très insatisfait")]
    [InlineData(2f, "Insatisfait")]
    [InlineData(3f, "Neutre")]
    [InlineData(4f, "Satisfait")]
    [InlineData(5f, "Très satisfait")]
    public void ToLabel_UsesConfiguredRatingBands(float score, string expected)
    {
        Assert.Equal(expected, SatisfactionLevelClassifier.ToLabel(score));
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(0.99f)]
    [InlineData(5.01f)]
    public void Classify_RejectsScoresOutsideThePredictionRange(float score)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SatisfactionLevelClassifier.Classify(score));
    }
}
