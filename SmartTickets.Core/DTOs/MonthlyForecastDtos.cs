using System.Globalization;
using SmartTickets.Core.Forecasting;

namespace SmartTickets.Core.DTOs;

public sealed class MonthlyForecastDto
{
    public bool IsAvailable { get; init; }
    public string? UnavailableReason { get; init; }
    public string? LastObservedMonth { get; init; }
    public IReadOnlyList<MonthlyForecastPointDto> Points { get; init; } =
        Array.Empty<MonthlyForecastPointDto>();

    public static MonthlyForecastDto From(MonthlyForecastResult result) => new()
    {
        IsAvailable = result.IsAvailable,
        UnavailableReason = result.UnavailableReason,
        LastObservedMonth = result.LastObservedMonth?.ToString("yyyy-MM", CultureInfo.InvariantCulture),
        Points = result.Points.Select(point => new MonthlyForecastPointDto
        {
            Month = point.Month.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            Value = point.Value,
            Horizon = point.Horizon,
            Method = point.Method.ToString()
        }).ToArray()
    };
}

public sealed class MonthlyForecastPointDto
{
    public string Month { get; init; } = string.Empty;
    public double Value { get; init; }
    public int Horizon { get; init; }
    public string Method { get; init; } = string.Empty;
}
