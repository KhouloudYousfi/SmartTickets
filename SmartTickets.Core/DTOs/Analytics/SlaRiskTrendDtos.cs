namespace SmartTickets.Core.DTOs.Analytics;

public sealed class SlaRiskTrendResponse
{
    public string CurrentMonth { get; init; } = string.Empty;
    public List<SlaRiskTrendPoint> Points { get; init; } = new();
    public double? CurrentRisk { get; init; }
    public double? RecentHistoricalAverage { get; init; }
    public double? DeltaPoints { get; init; }
    public string? Trend { get; init; }
    public int CurrentEligibleCount { get; init; }
    public int CurrentPredictionsSucceeded { get; init; }
    public int CurrentPredictionsFailed { get; init; }
    public int CurrentPredictionsUnavailable { get; init; }
    public string PredictionStatus { get; init; } = "NoValidData";
}

public sealed class SlaRiskTrendPoint
{
    public string Period { get; init; } = string.Empty;
    public string DataType { get; init; } = string.Empty;
    public int BreachCount { get; init; }
    public int TotalCount { get; init; }
    public double? Risk { get; init; }
    public int PredictionsSucceeded { get; init; }
    public int PredictionsFailed { get; init; }
    public int PredictionsUnavailable { get; init; }
}
