using SmartTickets.Core.Forecasting;
using ForecastMethod = SmartTickets.Core.Forecasting.MonthlyForecastMethod;

namespace SmartTickets.Tests.MonthlyForecasting;

public sealed class MonthlyForecastCalculatorTests
{
    [Fact]
    public void AppliesTheFourApprovedMethodsAndDynamicTargetMonths()
    {
        var currentMonth = new DateOnly(2026, 10, 1);
        var observations = BuildObservations(currentMonth, 12);

        var sla = MonthlyForecastCalculator.ForecastNextTwoMonths(
            observations, currentMonth, 0, 100,
            ForecastMethod.Naive,
            ForecastMethod.RecencyWeightedMovingAverage3);
        var satisfaction = MonthlyForecastCalculator.ForecastNextTwoMonths(
            observations.Select((item, index) => item with { Value = index % 5 + 1 }).ToArray(),
            currentMonth, 1, 5,
            ForecastMethod.MovingAverage3,
            ForecastMethod.RecencyWeightedMovingAverage3);

        Assert.True(sla.IsAvailable);
        Assert.Collection(sla.Points,
            point =>
            {
                Assert.Equal(new DateOnly(2026, 10, 1), point.Month);
                Assert.Equal(12d, point.Value);
                Assert.Equal(1, point.Horizon);
                Assert.Equal(ForecastMethod.Naive, point.Method);
            },
            point =>
            {
                Assert.Equal(new DateOnly(2026, 11, 1), point.Month);
                Assert.Equal(11.5d, point.Value, 12);
                Assert.Equal(2, point.Horizon);
                Assert.Equal(ForecastMethod.RecencyWeightedMovingAverage3, point.Method);
            });
        Assert.Equal(8d / 3d, satisfaction.Points[0].Value, 12);
        Assert.Equal(23d / 12d, satisfaction.Points[1].Value, 12);
    }

    [Fact]
    public void RequiresTwelveCompleteConsecutiveValidMonthsEndingBeforeCurrentMonth()
    {
        var currentMonth = new DateOnly(2026, 10, 1);
        var observations = BuildObservations(currentMonth, 12);

        AssertUnavailable(BuildObservations(currentMonth, 11), currentMonth, 0, 100, "12 mois");
        AssertUnavailable(
            observations.Select((item, index) => index == 5 ? item with { IsComplete = false } : item).ToArray(),
            currentMonth, 0, 100, "incomplet");
        var historyWithGap = observations.ToList();
        historyWithGap.RemoveAt(5);
        historyWithGap.Insert(0, observations[0] with { Month = currentMonth.AddMonths(-13) });
        AssertUnavailable(historyWithGap, currentMonth, 0, 100, "mois manquant");
        AssertUnavailable(
            observations.Select((item, index) => index == 4 ? item with { Volume = 0 } : item).ToArray(),
            currentMonth, 0, 100, "volume");
        AssertUnavailable(
            observations.Select((item, index) => index == 4 ? item with { Value = 101 } : item).ToArray(),
            currentMonth, 0, 100, "bornes");
        AssertUnavailable(
            observations.Select((item, index) => index == 4 ? item with { Value = 6 } : item).ToArray(),
            currentMonth, 1, 5, "bornes");
        AssertUnavailable(
            observations.Select(item => item with { Month = item.Month.AddMonths(-1) }).ToArray(),
            currentMonth, 0, 100, "immédiatement");
    }

    [Fact]
    public void ReturnsNoForecastPointsWhenHistoryIsUnavailable()
    {
        var result = MonthlyForecastCalculator.ForecastNextTwoMonths(
            Array.Empty<MonthlyForecastObservation>(),
            new DateOnly(2026, 10, 1),
            1,
            5,
            ForecastMethod.MovingAverage3,
            ForecastMethod.RecencyWeightedMovingAverage3);

        Assert.False(result.IsAvailable);
        Assert.NotNull(result.UnavailableReason);
        Assert.Empty(result.Points);
    }

    private static MonthlyForecastObservation[] BuildObservations(DateOnly currentMonth, int count) =>
        Enumerable.Range(0, count)
            .Select(index => new MonthlyForecastObservation(
                currentMonth.AddMonths(index - count),
                index + 1,
                10))
            .ToArray();

    private static void AssertUnavailable(
        IReadOnlyList<MonthlyForecastObservation> observations,
        DateOnly currentMonth,
        double minimum,
        double maximum,
        string reasonFragment)
    {
        var result = MonthlyForecastCalculator.ForecastNextTwoMonths(
            observations,
            currentMonth,
            minimum,
            maximum,
            ForecastMethod.Naive,
            ForecastMethod.RecencyWeightedMovingAverage3);

        Assert.False(result.IsAvailable);
        Assert.Contains(reasonFragment, result.UnavailableReason, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(result.Points);
    }
}
