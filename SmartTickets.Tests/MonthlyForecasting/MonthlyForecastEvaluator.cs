using System.Globalization;

namespace SmartTickets.Tests.MonthlyForecasting;

internal enum MonthlyForecastMethod
{
    Naive,
    HistoricalMean,
    VolumeWeightedMean,
    MovingAverage3,
    MovingAverage6,
    MovingAverage12,
    RecencyWeightedMovingAverage3,
    SimpleExponentialSmoothing,
    LeastSquares,
    ExtremePoints,
    Mayer,
    SeasonalNaive
}

internal sealed record MonthlyObservation(
    DateOnly Month,
    double Value,
    int Volume,
    bool IsComplete = true);

internal sealed record ForecastFold(
    DateOnly TargetMonth,
    double Actual,
    double RawForecast,
    double Forecast,
    double AbsoluteError,
    double SquaredError,
    bool WasClipped,
    string Parameters);

internal sealed record ForecastUnavailability(DateOnly TargetMonth, string Reason);

internal sealed record MethodEvaluation(
    MonthlyForecastMethod Method,
    int HorizonMonths,
    IReadOnlyList<ForecastFold> Folds,
    IReadOnlyList<ForecastUnavailability> UnavailableTargets,
    int ExternalClippedForecastCount,
    int InternalClippedForecastCount,
    double? Mae,
    double? Rmse,
    int? WinsAgainstNaive,
    int? CommonTargetCount,
    double? MeanAbsoluteErrorImprovementAgainstNaive,
    double? RmseImprovementAgainstNaive,
    string? UnavailableReason);

internal sealed record MonthlyForecastEvaluation(
    int HorizonMonths,
    int InitialTrainingMonths,
    IReadOnlyList<DateOnly> TargetMonths,
    IReadOnlyDictionary<MonthlyForecastMethod, MethodEvaluation> Methods);

internal sealed record MonthlyForecastResult(
    DateOnly TargetMonth,
    double? Value,
    double? RawValue,
    string Parameters,
    int MonthsUsed,
    int ClippedForecastCount,
    bool IsAvailable,
    string? UnavailableReason);

internal static class MonthlyForecastEvaluator
{
    private const int MinimumInnerSesTrainingMonths = 6;
    private const int MinimumSesInnerFolds = 3;
    private const int RecencyWindowMonths = 3;
    private const double BoundTolerance = 1e-10;
    private static readonly double[] SesAlphaGrid =
        Enumerable.Range(1, 19).Select(step => step * 0.05d).ToArray();
    private static readonly MonthlyForecastMethod[] CandidateMethods =
    [
        MonthlyForecastMethod.Naive,
        MonthlyForecastMethod.HistoricalMean,
        MonthlyForecastMethod.VolumeWeightedMean,
        MonthlyForecastMethod.MovingAverage3,
        MonthlyForecastMethod.MovingAverage6,
        MonthlyForecastMethod.MovingAverage12,
        MonthlyForecastMethod.RecencyWeightedMovingAverage3,
        MonthlyForecastMethod.SimpleExponentialSmoothing,
        MonthlyForecastMethod.LeastSquares,
        MonthlyForecastMethod.ExtremePoints,
        MonthlyForecastMethod.Mayer,
        MonthlyForecastMethod.SeasonalNaive
    ];

    public static MonthlyForecastEvaluation Evaluate(
        IReadOnlyList<MonthlyObservation> observations,
        int horizonMonths,
        int initialTrainingMonths,
        double minimum,
        double maximum)
    {
        ValidateBounds(minimum, maximum);
        ValidateObservations(observations, horizonMonths, minimum, maximum);
        if (initialTrainingMonths <= 0)
            throw new ArgumentOutOfRangeException(nameof(initialTrainingMonths));
        if (observations.Count < initialTrainingMonths + horizonMonths)
        {
            throw new ArgumentException(
                $"At least {initialTrainingMonths + horizonMonths} observations are required " +
                "to produce a walk-forward target at the requested horizon.",
                nameof(observations));
        }

        var folds = CandidateMethods.ToDictionary(
            method => method,
            _ => new List<ForecastFold>());
        var unavailableTargets = CandidateMethods.ToDictionary(
            method => method,
            _ => new List<ForecastUnavailability>());
        var externalClippedCounts = CandidateMethods.ToDictionary(method => method, _ => 0);
        var internalClippedCounts = CandidateMethods.ToDictionary(method => method, _ => 0);
        var targets = new List<DateOnly>();

        for (var targetIndex = initialTrainingMonths + horizonMonths - 1;
             targetIndex < observations.Count;
             targetIndex++)
        {
            var trainingCount = targetIndex - horizonMonths + 1;
            var training = observations.Take(trainingCount).ToArray();
            var target = observations[targetIndex];
            targets.Add(target.Month);

            foreach (var method in CandidateMethods)
            {
                var availability = GetAvailabilityReason(training, horizonMonths, method);
                if (availability is not null)
                {
                    unavailableTargets[method].Add(new ForecastUnavailability(target.Month, availability));
                    continue;
                }

                var prediction = ForecastRaw(training, horizonMonths, method, minimum, maximum);
                var boundedForecast = Math.Clamp(prediction.Value, minimum, maximum);
                var wasClipped = IsClipped(prediction.Value, boundedForecast);
                if (wasClipped)
                    externalClippedCounts[method]++;
                internalClippedCounts[method] += prediction.InternalClippedCount;

                var error = boundedForecast - target.Value;
                folds[method].Add(new ForecastFold(
                    target.Month,
                    target.Value,
                    prediction.Value,
                    boundedForecast,
                    Math.Abs(error),
                    error * error,
                    wasClipped,
                    prediction.Parameters));
            }
        }

        var naiveByTarget = folds[MonthlyForecastMethod.Naive]
            .ToDictionary(fold => fold.TargetMonth);
        var methodResults = new Dictionary<MonthlyForecastMethod, MethodEvaluation>();
        foreach (var method in CandidateMethods)
        {
            var methodFolds = folds[method];
            var common = methodFolds
                .Where(fold => naiveByTarget.ContainsKey(fold.TargetMonth))
                .Select(fold => (Forecast: fold, Naive: naiveByTarget[fold.TargetMonth]))
                .ToArray();
            var mae = MeanAbsoluteError(methodFolds);
            var rmse = RootMeanSquaredError(methodFolds);
            var commonMaeImprovement = common.Length == 0
                ? (double?)null
                : common.Average(pair => pair.Naive.AbsoluteError - pair.Forecast.AbsoluteError);
            var commonRmseImprovement = common.Length == 0
                ? (double?)null
                : Math.Sqrt(common.Average(pair => pair.Naive.SquaredError)) -
                  Math.Sqrt(common.Average(pair => pair.Forecast.SquaredError));
            var unavailableReason = methodFolds.Count > 0
                ? null
                : unavailableTargets[method].Select(item => item.Reason).Distinct().FirstOrDefault()
                  ?? "No walk-forward targets were available.";

            methodResults.Add(method, new MethodEvaluation(
                method,
                horizonMonths,
                methodFolds,
                unavailableTargets[method],
                externalClippedCounts[method],
                internalClippedCounts[method],
                mae,
                rmse,
                common.Length == 0
                    ? null
                    : common.Count(pair => pair.Forecast.AbsoluteError < pair.Naive.AbsoluteError),
                common.Length == 0 ? null : common.Length,
                commonMaeImprovement,
                commonRmseImprovement,
                unavailableReason));
        }

        return new MonthlyForecastEvaluation(
            horizonMonths,
            initialTrainingMonths,
            targets,
            methodResults);
    }

    public static MonthlyForecastResult ForecastNext(
        IReadOnlyList<MonthlyObservation> observations,
        int horizonMonths,
        MonthlyForecastMethod method,
        double minimum,
        double maximum)
    {
        ValidateBounds(minimum, maximum);
        ValidateObservations(observations, horizonMonths, minimum, maximum);
        if (!CandidateMethods.Contains(method))
            throw new ArgumentOutOfRangeException(nameof(method));

        var targetMonth = observations[^1].Month.AddMonths(horizonMonths);
        var unavailableReason = GetAvailabilityReason(observations, horizonMonths, method);
        if (unavailableReason is not null)
        {
            return new MonthlyForecastResult(
                targetMonth,
                null,
                null,
                string.Empty,
                observations.Count,
                0,
                false,
                unavailableReason);
        }

        var prediction = ForecastRaw(observations, horizonMonths, method, minimum, maximum);
        var bounded = Math.Clamp(prediction.Value, minimum, maximum);
        return new MonthlyForecastResult(
            targetMonth,
            bounded,
            prediction.Value,
            prediction.Parameters,
            observations.Count,
            IsClipped(prediction.Value, bounded) ? 1 : 0,
            true,
            null);
    }

    private static string? GetAvailabilityReason(
        IReadOnlyList<MonthlyObservation> training,
        int horizonMonths,
        MonthlyForecastMethod method)
    {
        var requiredMonths = method switch
        {
            MonthlyForecastMethod.MovingAverage3 or
            MonthlyForecastMethod.RecencyWeightedMovingAverage3 => 3,
            MonthlyForecastMethod.MovingAverage6 => 6,
            MonthlyForecastMethod.MovingAverage12 => 12,
            MonthlyForecastMethod.LeastSquares or MonthlyForecastMethod.ExtremePoints => 2,
            MonthlyForecastMethod.Mayer => 4,
            MonthlyForecastMethod.SimpleExponentialSmoothing =>
                MinimumInnerSesTrainingMonths + horizonMonths - 1 + MinimumSesInnerFolds,
            _ => 1
        };
        if (training.Count < requiredMonths)
        {
            return $"{method} requires at least {requiredMonths} complete training months; " +
                   $"{training.Count} were available.";
        }

        if (method == MonthlyForecastMethod.SeasonalNaive)
        {
            var seasonalIndex = training.Count + horizonMonths - 1 - 12;
            if (seasonalIndex < 0 || seasonalIndex >= training.Count)
                return "No observation for the target calendar month was known at this origin.";
        }

        return null;
    }

    private static ForecastValueResult ForecastRaw(
        IReadOnlyList<MonthlyObservation> training,
        int horizonMonths,
        MonthlyForecastMethod method,
        double minimum,
        double maximum)
    {
        var values = training.Select(item => item.Value).ToList();
        var volumes = training.Select(item => (double)item.Volume).ToArray();
        switch (method)
        {
            case MonthlyForecastMethod.Naive:
                return new ForecastValueResult(values[^1], "last complete month", 0);
            case MonthlyForecastMethod.HistoricalMean:
                return new ForecastValueResult(Mean(values), $"unweighted; n={values.Count}", 0);
            case MonthlyForecastMethod.VolumeWeightedMean:
                return new ForecastValueResult(
                    WeightedMean(values, volumes),
                    $"volume-weighted; n={values.Count}",
                    0);
            case MonthlyForecastMethod.MovingAverage3:
            case MonthlyForecastMethod.MovingAverage6:
            case MonthlyForecastMethod.MovingAverage12:
            {
                var window = method switch
                {
                    MonthlyForecastMethod.MovingAverage3 => 3,
                    MonthlyForecastMethod.MovingAverage6 => 6,
                    _ => 12
                };
                var forecast = 0d;
                for (var step = 0; step < horizonMonths; step++)
                {
                    forecast = Mean(values.TakeLast(window).ToArray());
                    values.Add(forecast);
                }

                return new ForecastValueResult(
                    forecast,
                    $"SMA; window={window}; horizon={horizonMonths} months",
                    0);
            }
            case MonthlyForecastMethod.RecencyWeightedMovingAverage3:
            {
                var forecast = 0d;
                for (var step = 0; step < horizonMonths; step++)
                {
                    var window = values.TakeLast(RecencyWindowMonths).ToArray();
                    forecast = WeightedMean(window, [1d, 2d, 3d]);
                    values.Add(forecast);
                }

                return new ForecastValueResult(
                    forecast,
                    "recency weighted; window=3; weights=1,2,3 oldest-to-newest; " +
                    $"horizon={horizonMonths} months",
                    0);
            }
            case MonthlyForecastMethod.SimpleExponentialSmoothing:
            {
                var selection = SelectAlpha(training, horizonMonths, minimum, maximum);
                var level = SimpleExponentialSmoothing(values, selection.Alpha);
                return new ForecastValueResult(
                    level,
                    $"SES; alpha={selection.Alpha.ToString("F2", CultureInfo.InvariantCulture)}; " +
                    $"inner horizon={horizonMonths} months; inner folds={selection.FoldCount}; " +
                    "grid=0.05..0.95 step 0.05",
                    selection.ClippedForecastCount);
            }
            case MonthlyForecastMethod.LeastSquares:
                return new ForecastValueResult(
                    LeastSquaresForecast(values, horizonMonths),
                    $"OLS; n={values.Count}; h={horizonMonths}",
                    0);
            case MonthlyForecastMethod.ExtremePoints:
                return new ForecastValueResult(
                    ExtremePointsForecast(values, horizonMonths),
                    $"first/last points; n={values.Count}; h={horizonMonths}",
                    0);
            case MonthlyForecastMethod.Mayer:
                return new ForecastValueResult(
                    MayerForecast(values, horizonMonths),
                    $"Mayer; equal halves; n={values.Count}; " +
                    $"odd center observation omitted; h={horizonMonths}",
                    0);
            case MonthlyForecastMethod.SeasonalNaive:
            {
                var index = training.Count + horizonMonths - 1 - 12;
                return new ForecastValueResult(
                    values[index],
                    $"seasonal naive; lag=12 months; source={training[index].Month:yyyy-MM}",
                    0);
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(method));
        }
    }

    private static AlphaSelection SelectAlpha(
        IReadOnlyList<MonthlyObservation> training,
        int horizonMonths,
        double minimum,
        double maximum)
    {
        var bestAlpha = SesAlphaGrid[0];
        var bestMeanSquaredError = double.PositiveInfinity;
        var bestClippedCount = 0;
        var foldCount = 0;
        var firstTargetIndex = MinimumInnerSesTrainingMonths + horizonMonths - 1;

        foreach (var candidateAlpha in SesAlphaGrid)
        {
            var squaredErrorSum = 0d;
            var candidateClippedCount = 0;
            var candidateFoldCount = 0;
            for (var targetIndex = firstTargetIndex;
                 targetIndex < training.Count;
                 targetIndex++)
            {
                var availableCount = targetIndex - horizonMonths + 1;
                var innerTraining = training.Take(availableCount)
                    .Select(item => item.Value)
                    .ToArray();
                var rawForecast = SimpleExponentialSmoothing(innerTraining, candidateAlpha);
                var forecast = Math.Clamp(rawForecast, minimum, maximum);
                if (IsClipped(rawForecast, forecast))
                    candidateClippedCount++;
                var error = forecast - training[targetIndex].Value;
                squaredErrorSum += error * error;
                candidateFoldCount++;
            }

            var meanSquaredError = squaredErrorSum / candidateFoldCount;
            if (meanSquaredError < bestMeanSquaredError - BoundTolerance)
            {
                bestMeanSquaredError = meanSquaredError;
                bestAlpha = candidateAlpha;
                bestClippedCount = candidateClippedCount;
                foldCount = candidateFoldCount;
            }
        }

        return new AlphaSelection(bestAlpha, foldCount, bestClippedCount);
    }

    private static double SimpleExponentialSmoothing(
        IReadOnlyList<double> values,
        double alpha)
    {
        var level = values[0];
        for (var index = 1; index < values.Count; index++)
            level = alpha * values[index] + (1d - alpha) * level;
        return level;
    }

    private static double LeastSquaresForecast(
        IReadOnlyList<double> values,
        int horizonMonths)
    {
        var xMean = (values.Count - 1) / 2d;
        var yMean = Mean(values);
        var numerator = 0d;
        var denominator = 0d;
        for (var index = 0; index < values.Count; index++)
        {
            numerator += (index - xMean) * (values[index] - yMean);
            denominator += (index - xMean) * (index - xMean);
        }

        var slope = numerator / denominator;
        return yMean + slope * (values.Count - 1 + horizonMonths - xMean);
    }

    private static double ExtremePointsForecast(
        IReadOnlyList<double> values,
        int horizonMonths)
    {
        var slope = (values[^1] - values[0]) / (values.Count - 1);
        return values[^1] + slope * horizonMonths;
    }

    private static double MayerForecast(
        IReadOnlyList<double> values,
        int horizonMonths)
    {
        var halfCount = values.Count / 2;
        var firstHalfXMean = Enumerable.Range(0, halfCount).Average(index => (double)index);
        var firstHalfYMean = Mean(values.Take(halfCount).ToArray());
        var secondHalfStart = values.Count - halfCount;
        var secondHalfXMean = Enumerable.Range(secondHalfStart, halfCount)
            .Average(index => (double)index);
        var secondHalfYMean = Mean(values.Skip(secondHalfStart).Take(halfCount).ToArray());
        var slope = (secondHalfYMean - firstHalfYMean) /
                    (secondHalfXMean - firstHalfXMean);
        var targetX = values.Count - 1 + horizonMonths;
        return firstHalfYMean + slope * (targetX - firstHalfXMean);
    }

    private static double WeightedMean(
        IReadOnlyList<double> values,
        IReadOnlyList<double> weights)
    {
        var weightedTotal = 0d;
        var totalWeight = 0d;
        for (var index = 0; index < values.Count; index++)
        {
            weightedTotal += values[index] * weights[index];
            totalWeight += weights[index];
        }

        return weightedTotal / totalWeight;
    }

    private static double Mean(IReadOnlyList<double> values) => values.Average();

    private static double? MeanAbsoluteError(IReadOnlyList<ForecastFold> folds) =>
        folds.Count == 0 ? null : folds.Average(fold => fold.AbsoluteError);

    private static double? RootMeanSquaredError(IReadOnlyList<ForecastFold> folds) =>
        folds.Count == 0 ? null : Math.Sqrt(folds.Average(fold => fold.SquaredError));

    private static bool IsClipped(double raw, double bounded) =>
        Math.Abs(raw - bounded) > BoundTolerance;

    private static void ValidateObservations(
        IReadOnlyList<MonthlyObservation> observations,
        int horizonMonths,
        double minimum,
        double maximum)
    {
        ArgumentNullException.ThrowIfNull(observations);
        if (horizonMonths <= 0)
            throw new ArgumentOutOfRangeException(nameof(horizonMonths));
        if (observations.Count == 0)
            throw new ArgumentException("At least one monthly observation is required.", nameof(observations));

        for (var index = 0; index < observations.Count; index++)
        {
            var observation = observations[index];
            if (observation.Month.Day != 1)
                throw new ArgumentException("Monthly dates must be the first day of each month.", nameof(observations));
            if (!observation.IsComplete)
                throw new ArgumentException("Partial months cannot be used as complete observations.", nameof(observations));
            if (!double.IsFinite(observation.Value))
                throw new ArgumentException("Monthly values must be finite.", nameof(observations));
            if (observation.Value < minimum || observation.Value > maximum)
                throw new ArgumentException("Monthly values must be within the indicator bounds.", nameof(observations));
            if (observation.Volume <= 0)
                throw new ArgumentException("Monthly volumes must be positive.", nameof(observations));
            if (index > 0 && observation.Month != observations[index - 1].Month.AddMonths(1))
                throw new ArgumentException(
                    "Monthly observations must be ordered, unique, and consecutive; gaps are not imputed.",
                    nameof(observations));
        }
    }

    private static void ValidateBounds(double minimum, double maximum)
    {
        if (!double.IsFinite(minimum) || !double.IsFinite(maximum) || minimum >= maximum)
            throw new ArgumentOutOfRangeException(nameof(minimum), "Forecast bounds must be finite and increasing.");
    }

    private sealed record ForecastValueResult(
        double Value,
        string Parameters,
        int InternalClippedCount);

    private sealed record AlphaSelection(
        double Alpha,
        int FoldCount,
        int ClippedForecastCount);
}
