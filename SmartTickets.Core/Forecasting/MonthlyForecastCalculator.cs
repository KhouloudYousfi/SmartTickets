namespace SmartTickets.Core.Forecasting;

public enum MonthlyForecastMethod
{
    Naive,
    MovingAverage3,
    RecencyWeightedMovingAverage3
}

public sealed record MonthlyForecastObservation(
    DateOnly Month,
    double Value,
    int Volume,
    bool IsComplete = true);

public sealed record MonthlyForecastPoint(
    DateOnly Month,
    double Value,
    int Horizon,
    MonthlyForecastMethod Method);

public sealed record MonthlyForecastResult(
    bool IsAvailable,
    string? UnavailableReason,
    DateOnly? LastObservedMonth,
    IReadOnlyList<MonthlyForecastPoint> Points);

public static class MonthlyForecastCalculator
{
    public const int MinimumObservationCount = 12;

    public static MonthlyForecastResult ForecastNextTwoMonths(
        IReadOnlyList<MonthlyForecastObservation> observations,
        DateOnly currentMonth,
        double minimum,
        double maximum,
        MonthlyForecastMethod oneMonthMethod,
        MonthlyForecastMethod twoMonthMethod)
    {
        ArgumentNullException.ThrowIfNull(observations);
        if (currentMonth.Day != 1)
            throw new ArgumentException("The current month must be represented by its first day.", nameof(currentMonth));
        if (!double.IsFinite(minimum) || !double.IsFinite(maximum) || minimum >= maximum)
            throw new ArgumentOutOfRangeException(nameof(minimum), "Forecast bounds must be finite and increasing.");

        var invalidReason = Validate(observations, currentMonth, minimum, maximum);
        if (invalidReason is not null)
            return Unavailable(invalidReason, observations.LastOrDefault()?.Month);

        var oneMonth = Forecast(observations, 1, oneMonthMethod, minimum, maximum);
        var twoMonths = Forecast(observations, 2, twoMonthMethod, minimum, maximum);
        if (!double.IsFinite(oneMonth) || !double.IsFinite(twoMonths))
            return Unavailable("Le calcul a produit une valeur non finie.", observations[^1].Month);

        return new MonthlyForecastResult(
            true,
            null,
            observations[^1].Month,
            [
                new MonthlyForecastPoint(currentMonth, oneMonth, 1, oneMonthMethod),
                new MonthlyForecastPoint(currentMonth.AddMonths(1), twoMonths, 2, twoMonthMethod)
            ]);
    }

    private static string? Validate(
        IReadOnlyList<MonthlyForecastObservation> observations,
        DateOnly currentMonth,
        double minimum,
        double maximum)
    {
        if (observations.Count < MinimumObservationCount)
            return $"Historique insuffisant : {MinimumObservationCount} mois complets consécutifs sont requis.";

        for (var index = 0; index < observations.Count; index++)
        {
            var observation = observations[index];
            if (observation.Month.Day != 1)
                return "Une observation mensuelle n'est pas datée du premier jour du mois.";
            if (!observation.IsComplete)
                return $"Le mois {observation.Month:yyyy-MM} est incomplet.";
            if (!double.IsFinite(observation.Value))
                return $"La valeur du mois {observation.Month:yyyy-MM} n'est pas finie.";
            if (observation.Value < minimum || observation.Value > maximum)
                return $"La valeur du mois {observation.Month:yyyy-MM} est hors des bornes autorisées ({minimum} à {maximum}).";
            if (observation.Volume <= 0)
                return $"Le volume du mois {observation.Month:yyyy-MM} doit être positif.";
            if (index > 0 && observation.Month != observations[index - 1].Month.AddMonths(1))
                return "L'historique mensuel contient un mois manquant ou désordonné; aucune imputation n'est appliquée.";
        }

        if (observations[^1].Month != currentMonth.AddMonths(-1))
            return "Le dernier mois complet disponible ne précède pas immédiatement le mois courant.";

        return null;
    }

    private static double Forecast(
        IReadOnlyList<MonthlyForecastObservation> observations,
        int horizon,
        MonthlyForecastMethod method,
        double minimum,
        double maximum)
    {
        var values = observations.Select(observation => observation.Value).ToList();
        var forecast = 0d;
        for (var step = 0; step < horizon; step++)
        {
            forecast = method switch
            {
                MonthlyForecastMethod.Naive => values[^1],
                MonthlyForecastMethod.MovingAverage3 => values.TakeLast(3).Average(),
                MonthlyForecastMethod.RecencyWeightedMovingAverage3 =>
                    (values[^3] + 2d * values[^2] + 3d * values[^1]) / 6d,
                _ => throw new ArgumentOutOfRangeException(nameof(method))
            };
            forecast = Math.Clamp(forecast, minimum, maximum);
            values.Add(forecast);
        }

        return forecast;
    }

    private static MonthlyForecastResult Unavailable(string reason, DateOnly? lastObservedMonth) =>
        new(false, reason, lastObservedMonth, Array.Empty<MonthlyForecastPoint>());
}
