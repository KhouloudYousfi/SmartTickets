using System.Globalization;
using Xunit.Abstractions;

namespace SmartTickets.Tests.MonthlyForecasting;

public sealed class MonthlyForecastEvaluatorTests
{
    private readonly ITestOutputHelper _output;

    public MonthlyForecastEvaluatorTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static readonly MonthlySnapshot[] Snapshot =
    [
        new("2024-06", 332, 43, 1331, 332),
        new("2024-07", 321, 52, 1326, 321),
        new("2024-08", 195, 35, 796, 195),
        new("2024-09", 351, 68, 1433, 351),
        new("2024-10", 371, 57, 1501, 371),
        new("2024-11", 358, 65, 1458, 358),
        new("2024-12", 377, 68, 1531, 377),
        new("2025-01", 414, 86, 1705, 414),
        new("2025-02", 343, 49, 1385, 343),
        new("2025-03", 376, 78, 1541, 376),
        new("2025-04", 361, 60, 1449, 361),
        new("2025-05", 356, 71, 1431, 356),
        new("2025-06", 354, 70, 1438, 354),
        new("2025-07", 380, 70, 1573, 380),
        new("2025-08", 219, 44, 890, 219),
        new("2025-09", 363, 71, 1490, 363),
        new("2025-10", 372, 62, 1523, 372),
        new("2025-11", 367, 64, 1493, 367),
        new("2025-12", 377, 64, 1534, 377),
        new("2026-01", 396, 80, 1605, 396),
        new("2026-02", 339, 68, 1387, 339),
        new("2026-03", 374, 71, 1536, 374),
        new("2026-04", 390, 70, 1564, 390),
        new("2026-05", 375, 75, 1534, 375),
        new("2026-06", 273, 42, 1105, 273),
        new("2026-07", 270, 42, 1083, 270),
        new("2026-08", 270, 42, 1089, 270),
        new("2026-09", 690, 105, 2772, 690)
    ];

    [Fact]
    public void EvaluatesAllApplicableMethodsOnCommonTwoMonthTargets()
    {
        var evaluation = MonthlyForecastEvaluator.Evaluate(BuildSlaSeries(), 2, 12, 0, 100);

        Assert.Equal(2, evaluation.HorizonMonths);
        Assert.Equal(12, evaluation.InitialTrainingMonths);
        Assert.Equal(15, evaluation.TargetMonths.Count);
        Assert.Equal(new DateOnly(2025, 7, 1), evaluation.TargetMonths[0]);
        Assert.Equal(new DateOnly(2026, 9, 1), evaluation.TargetMonths[^1]);
        Assert.All(evaluation.Methods.Values, result =>
        {
            Assert.Equal(15, result.Folds.Count);
            Assert.Equal(evaluation.TargetMonths, result.Folds.Select(fold => fold.TargetMonth));
            Assert.NotNull(result.Mae);
            Assert.NotNull(result.Rmse);
        });
    }

    [Fact]
    public void AcceptsExactlyTheFirstWalkForwardTargetAndRejectsOneMonthLess()
    {
        var exactlyEnough = BuildSeries(14);
        var evaluation = MonthlyForecastEvaluator.Evaluate(exactlyEnough, 2, 12, 0, 100);

        Assert.Single(evaluation.TargetMonths);
        Assert.Equal(exactlyEnough[^1].Month, evaluation.TargetMonths[0]);
        Assert.Throws<ArgumentException>(() =>
            MonthlyForecastEvaluator.Evaluate(exactlyEnough.Take(13).ToArray(), 2, 12, 0, 100));
    }

    [Fact]
    public void DoesNotCalculateMetricsWhenASeasonalMethodHasNoKnownSource()
    {
        var evaluation = MonthlyForecastEvaluator.Evaluate(BuildSeries(26), 13, 12, 0, 100);
        var seasonal = evaluation.Methods[MonthlyForecastMethod.SeasonalNaive];
        var naive = evaluation.Methods[MonthlyForecastMethod.Naive];

        Assert.Empty(seasonal.Folds);
        Assert.Null(seasonal.Mae);
        Assert.Null(seasonal.Rmse);
        Assert.Null(seasonal.WinsAgainstNaive);
        Assert.Contains("No observation", seasonal.UnavailableReason);
        Assert.Equal(evaluation.TargetMonths.Count, naive.Folds.Count);
        Assert.NotNull(naive.Mae);
        Assert.NotNull(naive.Rmse);
    }

    [Fact]
    public void CalculatesKnownMaeRmseAndBaselineWinsIndependently()
    {
        var series = new[]
        {
            Observation(0, 1d),
            Observation(1, 2d),
            Observation(2, 4d),
            Observation(3, 3d)
        };
        var evaluation = MonthlyForecastEvaluator.Evaluate(series, 1, 2, 0, 100);
        var naive = evaluation.Methods[MonthlyForecastMethod.Naive];
        var mean = evaluation.Methods[MonthlyForecastMethod.HistoricalMean];

        Assert.Equal((2d + 1d) / 2d, naive.Mae!.Value, 12);
        Assert.Equal(Math.Sqrt((4d + 1d) / 2d), naive.Rmse!.Value, 12);
        Assert.Equal((2.5d + 2d / 3d) / 2d, mean.Mae!.Value, 12);
        Assert.Equal(Math.Sqrt((2.5d * 2.5d + 2d / 3d * 2d / 3d) / 2d), mean.Rmse!.Value, 12);
        Assert.Equal(1, mean.WinsAgainstNaive);
        Assert.Equal(2, mean.CommonTargetCount);
        Assert.Equal(((2d - 2.5d) + (1d - 2d / 3d)) / 2d,
            mean.MeanAbsoluteErrorImprovementAgainstNaive!.Value, 12);
    }

    [Fact]
    public void ForecastsMovingAveragesRecursivelyAtOneAndTwoMonths()
    {
        var series = Enumerable.Range(1, 12)
            .Select(index => Observation(index - 1, (double)index))
            .ToArray();

        Assert.Equal(11d, Forecast(series, 1, MonthlyForecastMethod.MovingAverage3), 12);
        Assert.Equal(34d / 3d, Forecast(series, 2, MonthlyForecastMethod.MovingAverage3), 12);
        Assert.Equal(9.5d, Forecast(series, 1, MonthlyForecastMethod.MovingAverage6), 12);
        Assert.Equal(59.5d / 6d, Forecast(series, 2, MonthlyForecastMethod.MovingAverage6), 12);
        Assert.Equal(6.5d, Forecast(series, 1, MonthlyForecastMethod.MovingAverage12), 12);
        Assert.Equal(167d / 24d, Forecast(series, 2, MonthlyForecastMethod.MovingAverage12), 12);
    }

    [Fact]
    public void CalculatesVolumeAndRecencyWeightedMeansSeparately()
    {
        var series = new[]
        {
            Observation(0, 1d, 3),
            Observation(1, 3d, 1),
            Observation(2, 5d, 2)
        };
        var volumeWeighted = MonthlyForecastEvaluator.ForecastNext(
            series, 1, MonthlyForecastMethod.VolumeWeightedMean, 0, 100);
        var recentWeighted = MonthlyForecastEvaluator.ForecastNext(
            series, 1, MonthlyForecastMethod.RecencyWeightedMovingAverage3, 0, 100);

        Assert.Equal(16d / 6d, volumeWeighted.Value!.Value, 12);
        Assert.Equal(22d / 6d, recentWeighted.Value!.Value, 12);
        Assert.Contains("volume-weighted", volumeWeighted.Parameters);
        Assert.Contains("weights=1,2,3", recentWeighted.Parameters);
    }

    [Fact]
    public void RecencyWeightedMovingAverageUsesItsRecursiveSecondStep()
    {
        var series = Enumerable.Range(1, 12)
            .Select(index => Observation(index - 1, (double)index))
            .ToArray();
        var secondStep = Forecast(series, 2, MonthlyForecastMethod.RecencyWeightedMovingAverage3);

        Assert.Equal(69d / 6d, secondStep, 12);
    }

    [Fact]
    public void TrendMethodsAndMayerOddObservationRuleMatchKnownSeries()
    {
        var evenLinear = Enumerable.Range(0, 6)
            .Select(index => Observation(index, 10d + 2d * index))
            .ToArray();
        var oddLinear = Enumerable.Range(0, 5)
            .Select(index => Observation(index, 10d + 2d * index))
            .ToArray();

        Assert.Equal(24d, Forecast(evenLinear, 2, MonthlyForecastMethod.LeastSquares), 12);
        Assert.Equal(24d, Forecast(evenLinear, 2, MonthlyForecastMethod.ExtremePoints), 12);
        Assert.Equal(24d, Forecast(evenLinear, 2, MonthlyForecastMethod.Mayer), 12);
        Assert.Equal(22d, Forecast(oddLinear, 2, MonthlyForecastMethod.Mayer), 12);
    }

    [Fact]
    public void SeasonalNaiveUsesOnlyTheKnownObservationForTheTargetCalendarMonth()
    {
        var series = Enumerable.Range(0, 14)
            .Select(index => Observation(index, index + 1d))
            .ToArray();
        var forecast = MonthlyForecastEvaluator.ForecastNext(
            series, 2, MonthlyForecastMethod.SeasonalNaive, 0, 100);
        var changedFuture = series.ToArray();
        changedFuture[^1] = changedFuture[^1] with { Value = 90d };
        var sameOriginForecast = MonthlyForecastEvaluator.ForecastNext(
            changedFuture, 2, MonthlyForecastMethod.SeasonalNaive, 0, 100);

        Assert.Equal(4d, forecast.Value!.Value, 12);
        Assert.Equal(forecast.RawValue, sameOriginForecast.RawValue);
        Assert.Contains("source=2024-04", forecast.Parameters);
    }

    [Fact]
    public void SelectsSesAlphaWithNestedValidationAtTheSameHorizon()
    {
        var series = BuildSeries(14);
        var forecast = MonthlyForecastEvaluator.ForecastNext(
            series, 2, MonthlyForecastMethod.SimpleExponentialSmoothing, 0, 100);
        var evaluation = MonthlyForecastEvaluator.Evaluate(series, 2, 12, 0, 100);
        var ses = evaluation.Methods[MonthlyForecastMethod.SimpleExponentialSmoothing];

        Assert.True(forecast.IsAvailable);
        Assert.Contains("inner horizon=2 months; inner folds=7", forecast.Parameters);
        Assert.Contains("grid=0.05..0.95 step 0.05", forecast.Parameters);
        Assert.Equal(0, ses.InternalClippedForecastCount);
    }

    [Fact]
    public void ReportsMethodSpecificInsufficientHistoryWithoutBreakingOtherResults()
    {
        var series = BuildSeries(12);
        var evaluation = MonthlyForecastEvaluator.Evaluate(series, 1, 8, 0, 100);
        var moving12 = evaluation.Methods[MonthlyForecastMethod.MovingAverage12];
        var ses = evaluation.Methods[MonthlyForecastMethod.SimpleExponentialSmoothing];
        var seasonal = evaluation.Methods[MonthlyForecastMethod.SeasonalNaive];
        var naive = evaluation.Methods[MonthlyForecastMethod.Naive];
        var finalMoving12 = MonthlyForecastEvaluator.ForecastNext(
            series.Take(11).ToArray(), 1, MonthlyForecastMethod.MovingAverage12, 0, 100);

        Assert.Empty(moving12.Folds);
        Assert.Null(moving12.Mae);
        Assert.Contains("requires at least 12", moving12.UnavailableReason);
        Assert.Equal(3, ses.Folds.Count);
        Assert.Single(ses.UnavailableTargets);
        Assert.Contains("requires at least 9", ses.UnavailableTargets[0].Reason);
        Assert.Empty(seasonal.Folds);
        Assert.Contains("No observation", seasonal.UnavailableReason);
        Assert.NotEmpty(naive.Folds);
        Assert.NotNull(naive.Mae);
        Assert.False(finalMoving12.IsAvailable);
        Assert.Null(finalMoving12.Value);
        Assert.Contains("requires at least 12", finalMoving12.UnavailableReason);
    }

    [Fact]
    public void PreservesRawTrendForecastAndBoundsBothSlaAndSatisfactionScales()
    {
        var highSla = Enumerable.Range(0, 12)
            .Select(index => Observation(index, index < 11 ? index * 10d : 100d))
            .ToArray();
        var lowSla = Enumerable.Range(0, 12)
            .Select(index => Observation(index, index < 11 ? 100d - index * 10d : 0d))
            .ToArray();
        var highSatisfaction = Enumerable.Range(0, 12)
            .Select(index => Observation(index, index < 11 ? 1d + index * 0.4d : 5d))
            .ToArray();
        var lowSatisfaction = Enumerable.Range(0, 12)
            .Select(index => Observation(index, index < 11 ? 5d - index * 0.4d : 1d))
            .ToArray();
        var forecasts = new[]
        {
            MonthlyForecastEvaluator.ForecastNext(highSla, 2, MonthlyForecastMethod.LeastSquares, 0, 100),
            MonthlyForecastEvaluator.ForecastNext(lowSla, 2, MonthlyForecastMethod.LeastSquares, 0, 100),
            MonthlyForecastEvaluator.ForecastNext(highSatisfaction, 2, MonthlyForecastMethod.LeastSquares, 1, 5),
            MonthlyForecastEvaluator.ForecastNext(lowSatisfaction, 2, MonthlyForecastMethod.LeastSquares, 1, 5)
        };

        Assert.True(forecasts[0].RawValue > 100d);
        Assert.True(forecasts[1].RawValue < 0d);
        Assert.True(forecasts[2].RawValue > 5d);
        Assert.True(forecasts[3].RawValue < 1d);
        Assert.Equal(new[] { 100d, 0d, 5d, 1d }, forecasts.Select(item => item.Value!.Value));
        Assert.All(forecasts, forecast => Assert.Equal(1, forecast.ClippedForecastCount));
        Assert.Equal(0, MonthlyForecastEvaluator.ForecastNext(
            highSla, 2, MonthlyForecastMethod.Naive, 0, 100).ClippedForecastCount);
        Assert.Equal(0, MonthlyForecastEvaluator.ForecastNext(
            highSla, 2, MonthlyForecastMethod.SimpleExponentialSmoothing, 0, 100)
            .ClippedForecastCount);
    }

    [Fact]
    public void UsesTwoMonthWalkForwardOriginsWithoutFutureLeakage()
    {
        var original = BuildSeries(16);
        var changedFuture = original.ToArray();
        changedFuture[13] = changedFuture[13] with { Value = 99d };
        changedFuture[14] = changedFuture[14] with { Value = 0d };
        changedFuture[15] = changedFuture[15] with { Value = 80d };

        var originalEvaluation = MonthlyForecastEvaluator.Evaluate(original, 2, 12, 0, 100);
        var changedEvaluation = MonthlyForecastEvaluator.Evaluate(changedFuture, 2, 12, 0, 100);

        foreach (var method in originalEvaluation.Methods.Keys)
        {
            var firstOriginal = originalEvaluation.Methods[method].Folds.FirstOrDefault();
            var firstChanged = changedEvaluation.Methods[method].Folds.FirstOrDefault();
            if (firstOriginal is null)
                continue;
            Assert.Equal(firstOriginal.RawForecast, firstChanged!.RawForecast, 12);
            Assert.Equal(firstOriginal.Parameters, firstChanged.Parameters);
        }
    }

    [Fact]
    public void RejectsEmptyDuplicateUnorderedNonFirstDayPartialAndInvalidObservations()
    {
        var valid = BuildSeries(14);
        Assert.Throws<ArgumentException>(() =>
            MonthlyForecastEvaluator.ForecastNext([], 1, MonthlyForecastMethod.Naive, 0, 100));
        Assert.Throws<ArgumentException>(() =>
            MonthlyForecastEvaluator.ForecastNext(
                [valid[0], valid[0]], 1, MonthlyForecastMethod.Naive, 0, 100));
        Assert.Throws<ArgumentException>(() =>
            MonthlyForecastEvaluator.ForecastNext(
                [valid[0], valid[2]], 1, MonthlyForecastMethod.Naive, 0, 100));
        Assert.Throws<ArgumentException>(() =>
            MonthlyForecastEvaluator.ForecastNext(
                [valid[1], valid[0]], 1, MonthlyForecastMethod.Naive, 0, 100));
        Assert.Throws<ArgumentException>(() =>
            MonthlyForecastEvaluator.ForecastNext(
                [valid[0] with { Month = valid[0].Month.AddDays(1) }], 1,
                MonthlyForecastMethod.Naive, 0, 100));
        Assert.Throws<ArgumentException>(() =>
            MonthlyForecastEvaluator.ForecastNext(
                [valid[0] with { IsComplete = false }], 1, MonthlyForecastMethod.Naive, 0, 100));
        Assert.Throws<ArgumentException>(() =>
            MonthlyForecastEvaluator.ForecastNext(
                [valid[0] with { Volume = 0 }], 1, MonthlyForecastMethod.Naive, 0, 100));
        Assert.Throws<ArgumentException>(() =>
            MonthlyForecastEvaluator.ForecastNext(
                [valid[0] with { Value = double.NaN }], 1, MonthlyForecastMethod.Naive, 0, 100));
        Assert.Throws<ArgumentException>(() =>
            MonthlyForecastEvaluator.ForecastNext(
                [valid[0] with { Value = 101d }], 1, MonthlyForecastMethod.Naive, 0, 100));
    }

    [Fact]
    public void UsesVerifiedSqlSnapshotForBothMonthlySeries()
    {
        var sla = BuildSlaSeries();
        var satisfaction = BuildSatisfactionSeries();
        Assert.Equal(28, sla.Count);
        Assert.Equal(28, satisfaction.Count);
        Assert.Equal(new DateOnly(2024, 6, 1), sla[0].Month);
        Assert.Equal(new DateOnly(2026, 9, 1), sla[^1].Month);
        Assert.Equal(9964, sla.Sum(item => item.Volume));
        Assert.Equal(1772, sla.Sum(item => (int)Math.Round(item.Value * item.Volume / 100d)));
        Assert.Equal(9964, satisfaction.Sum(item => item.Volume));
        Assert.Equal(40503d, Snapshot.Sum(item => (double)item.NoteSum));
        Assert.Equal(40503d, satisfaction.Sum(item => item.Value * item.Volume), 8);
    }

    [Fact]
    public void EvaluatesVerifiedSnapshotAndWritesAllCandidateMetrics()
    {
        var sla = MonthlyForecastEvaluator.Evaluate(BuildSlaSeries(), 2, 12, 0, 100);
        var satisfaction = MonthlyForecastEvaluator.Evaluate(BuildSatisfactionSeries(), 2, 12, 1, 5);

        WriteMetrics("SLA (points de pourcentage)", BuildSlaSeries(), sla, 0, 100);
        WriteMetrics("Satisfaction (points / 5)", BuildSatisfactionSeries(), satisfaction, 1, 5);
        Assert.All(sla.Methods.Values, AssertHasUsableMetrics);
        Assert.All(satisfaction.Methods.Values, AssertHasUsableMetrics);
    }

    [Fact]
    public void ReproducesAllResultsExactly()
    {
        var series = BuildSatisfactionSeries();
        var first = MonthlyForecastEvaluator.Evaluate(series, 2, 12, 1, 5);
        var second = MonthlyForecastEvaluator.Evaluate(series, 2, 12, 1, 5);

        foreach (var method in first.Methods.Keys)
        {
            Assert.Equal(first.Methods[method].Mae, second.Methods[method].Mae);
            Assert.Equal(first.Methods[method].Rmse, second.Methods[method].Rmse);
            Assert.Equal(
                first.Methods[method].Folds.Select(fold => fold.RawForecast),
                second.Methods[method].Folds.Select(fold => fold.RawForecast));
        }
    }

    private static void AssertHasUsableMetrics(MethodEvaluation result)
    {
        Assert.NotEmpty(result.Folds);
        Assert.True(double.IsFinite(result.Mae!.Value));
        Assert.True(double.IsFinite(result.Rmse!.Value));
    }

    private static double Forecast(
        IReadOnlyList<MonthlyObservation> series,
        int horizon,
        MonthlyForecastMethod method) =>
        MonthlyForecastEvaluator.ForecastNext(series, horizon, method, 0, 100).Value!.Value;

    private static IReadOnlyList<MonthlyObservation> BuildSlaSeries() =>
        Snapshot.Select(item => new MonthlyObservation(
            ParseMonth(item.Month),
            item.BreachCount * 100d / item.SlaEligibleCount,
            item.SlaEligibleCount)).ToArray();

    private static IReadOnlyList<MonthlyObservation> BuildSatisfactionSeries() =>
        Snapshot.Select(item => new MonthlyObservation(
            ParseMonth(item.Month),
            item.NoteSum / (double)item.NoteCount,
            item.NoteCount)).ToArray();

    private static MonthlyObservation[] BuildSeries(int count) =>
        Enumerable.Range(0, count)
            .Select(index => Observation(index, 10d + index % 5))
            .ToArray();

    private static MonthlyObservation Observation(int monthOffset, double value, int volume = 10) =>
        new(new DateOnly(2024, 1, 1).AddMonths(monthOffset), value, volume);

    private static DateOnly ParseMonth(string month)
    {
        var parsed = DateTime.ParseExact(
            month,
            "yyyy-MM",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None);
        return new DateOnly(parsed.Year, parsed.Month, 1);
    }

    private void WriteMetrics(
        string indicator,
        IReadOnlyList<MonthlyObservation> series,
        MonthlyForecastEvaluation evaluation,
        double minimum,
        double maximum)
    {
        _output.WriteLine(
            $"{indicator}: horizon={evaluation.HorizonMonths}; " +
            $"targets={evaluation.TargetMonths.Count} " +
            $"{evaluation.TargetMonths[0]:yyyy-MM}..{evaluation.TargetMonths[^1]:yyyy-MM}");
        foreach (var result in evaluation.Methods.Values.OrderBy(result => result.Method))
        {
            _output.WriteLine(
                $"{result.Method}: folds={result.Folds.Count}; " +
                $"MAE={Format(result.Mae)}; RMSE={Format(result.Rmse)}; " +
                $"delta-MAE-vs-naive={Format(result.MeanAbsoluteErrorImprovementAgainstNaive)}; " +
                $"delta-RMSE-vs-naive={Format(result.RmseImprovementAgainstNaive)}; " +
                $"wins={Format(result.WinsAgainstNaive)}/{Format(result.CommonTargetCount)}; " +
                $"clipped-external={result.ExternalClippedForecastCount}; " +
                $"clipped-internal={result.InternalClippedForecastCount}; " +
                $"params={string.Join(" | ", result.Folds.Select(fold => fold.Parameters).Distinct())}; " +
                $"unavailable={result.UnavailableReason ?? "none"}");

            if (result.Folds.Count > 0)
            {
                var splitIndex = result.Folds.Count / 2;
                WriteSubperiod(indicator, result, 0, splitIndex);
                WriteSubperiod(indicator, result, splitIndex, result.Folds.Count - splitIndex);
            }
        }

        foreach (var method in evaluation.Methods.Keys.OrderBy(method => method))
        {
            var forecast = MonthlyForecastEvaluator.ForecastNext(
                series, evaluation.HorizonMonths, method, minimum, maximum);
            _output.WriteLine(
                $"Next {indicator} {forecast.TargetMonth:yyyy-MM} {method}: " +
                $"raw={Format(forecast.RawValue)}; bounded={Format(forecast.Value)}; " +
                $"clipped={forecast.ClippedForecastCount}; " +
                $"params={forecast.Parameters}; unavailable={forecast.UnavailableReason ?? "none"}");
        }
    }

    private void WriteSubperiod(
        string indicator,
        MethodEvaluation evaluation,
        int start,
        int count)
    {
        if (count == 0)
            return;
        var folds = evaluation.Folds.Skip(start).Take(count).ToArray();
        _output.WriteLine(
            $"{indicator} subperiod {folds[0].TargetMonth:yyyy-MM}..{folds[^1].TargetMonth:yyyy-MM} " +
            $"{evaluation.Method}: MAE={Format(folds.Average(fold => fold.AbsoluteError))}; " +
            $"RMSE={Format(Math.Sqrt(folds.Average(fold => fold.SquaredError)))}; n={folds.Length}");
    }

    private static string Format(double? value) =>
        value?.ToString("F8", CultureInfo.InvariantCulture) ?? "unavailable";

    private static string Format(int? value) =>
        value?.ToString(CultureInfo.InvariantCulture) ?? "unavailable";

    private sealed record MonthlySnapshot(
        string Month,
        int SlaEligibleCount,
        int BreachCount,
        int NoteSum,
        int NoteCount);
}
