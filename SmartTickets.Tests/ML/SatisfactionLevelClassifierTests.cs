using SmartTickets.ML.DTOs;

namespace SmartTickets.Tests.ML;

public sealed class SatisfactionLevelClassifierTests
{
    [Theory]
    [InlineData(2.49f, NiveauSatisfaction.Insatisfait)]
    [InlineData(2.5f, NiveauSatisfaction.Neutre)]
    [InlineData(2.51f, NiveauSatisfaction.Neutre)]
    [InlineData(3.49f, NiveauSatisfaction.Neutre)]
    [InlineData(3.5f, NiveauSatisfaction.Satisfait)]
    [InlineData(3.51f, NiveauSatisfaction.Satisfait)]
    public void Classify_UsesUnroundedScoreThresholds(float score, NiveauSatisfaction expected)
    {
        Assert.Equal(expected, SatisfactionLevelClassifier.Classify(score));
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
