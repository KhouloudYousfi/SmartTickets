namespace SmartTickets.Core.DTOs.Satisfaction;

using SmartTickets.Core.DTOs;

public static class SatisfactionBusinessRules
{
    public const double VeryLowSatisfactionThreshold = 2d;
    public const double LowSatisfactionThreshold = 3d;
    public const double SatisfiedSatisfactionThreshold = 4d;
    public const double VerySatisfiedSatisfactionThreshold = 5d;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
    public const int ClientTrendPeriodMonths = 3;
    public const int MinimumClientTrendNotesPerPeriod = 5;
    public const string DefaultSort = "predictedSatisfaction";
    public const string DefaultSortDirection = "asc";
    public const double TrendStabilityThreshold = 0.05d;

    public static readonly IReadOnlySet<string> AllowedSorts =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "predictedSatisfaction",
            "date"
        };
}

public sealed class SatisfactionDashboardResponse
{
    public string? DashboardRunId { get; init; }
    public int TotalEligible { get; init; }
    public int SuccessfulPredictions { get; init; }
    public int FailedPredictions { get; init; }
    public int PredictionPopulationCount => SuccessfulPredictions;
    public IReadOnlyList<SatisfactionDistributionItem> PredictionDistribution => Distribution;
    public int RiskTicketCount => Kpis.AtRiskTickets;
    public bool IsPartialResult { get; init; }
    public SatisfactionDashboardKpis Kpis { get; init; } = new();
    public IReadOnlyList<SatisfactionDistributionItem> Distribution { get; init; } = Array.Empty<SatisfactionDistributionItem>();
    public IReadOnlyList<SatisfactionGroupItem> ByCategory { get; init; } = Array.Empty<SatisfactionGroupItem>();
    public IReadOnlyList<SatisfactionGroupItem> ByAgent { get; init; } = Array.Empty<SatisfactionGroupItem>();
    public IReadOnlyList<SatisfactionTrendPoint> TrendPoints { get; init; } = Array.Empty<SatisfactionTrendPoint>();
    public IReadOnlyList<SatisfactionScoreBucket> ScoreDistribution { get; init; } = Array.Empty<SatisfactionScoreBucket>();
    public IReadOnlyList<SatisfactionPriorityCell> SatisfactionByPriority { get; init; } = Array.Empty<SatisfactionPriorityCell>();
    public SatisfactionRiskTicketPage RiskTickets { get; init; } = new();
    public SatisfactionPredictionScoreDiagnostics ScoreDiagnostics { get; init; } = new();
    public SatisfactionModelPerformance? ModelPerformance { get; init; }
    public SatisfactionClientTrendAnalysis ClientTrends { get; init; } = new();
    public IReadOnlyList<SatisfactionHistoryPoint> ActualVsPredicted { get; init; } = Array.Empty<SatisfactionHistoryPoint>();
    public MonthlyForecastDto MonthlyForecast { get; init; } = new();
    public SatisfactionPartialMonthObservationDto? CurrentMonthRecordedObservation { get; init; }
    public int RecordedNoteCount { get; init; }
    public double? AverageRecordedSatisfaction { get; init; }
    public double? MedianRecordedSatisfaction { get; init; }
    public IReadOnlyList<SatisfactionRecordedScoreBucket> RecordedScoreDistribution { get; init; } =
        Array.Empty<SatisfactionRecordedScoreBucket>();
}

public sealed class SatisfactionClientTrendAnalysis
{
    public string PreviousPeriodStart { get; init; } = string.Empty;
    public string RecentPeriodStart { get; init; } = string.Empty;
    public int PeriodMonths { get; init; }
    public int MinimumNotesPerPeriod { get; init; }
    public IReadOnlyList<SatisfactionClientTrendItem> Clients { get; init; } = Array.Empty<SatisfactionClientTrendItem>();
}

public sealed class SatisfactionClientTrendItem
{
    public int ClientId { get; init; }
    public string ClientName { get; init; } = string.Empty;
    public double PreviousAverage { get; init; }
    public int PreviousNoteCount { get; init; }
    public double RecentAverage { get; init; }
    public int RecentNoteCount { get; init; }
    public double ChangeInAverage { get; init; }
}

public sealed class SatisfactionPredictionScoreDiagnostics
{
    public int PredictionCount { get; init; }
    public int RawScoreCount { get; init; }
    public double? MinimumRawScore { get; init; }
    public double? MaximumRawScore { get; init; }
    public double? MeanRawScore { get; init; }
    public double? MinimumDisplayedScore { get; init; }
    public double? MaximumDisplayedScore { get; init; }
    public double? MeanDisplayedScore { get; init; }
    public int CountBelow2 { get; init; }
    public int Count2ToLessThan3 { get; init; }
    public int Count3ToLessThan4 { get; init; }
    public int Count4ToLessThan5 { get; init; }
    public int CountAt5 { get; init; }
}

public sealed class SatisfactionDashboardKpis
{
    public int TicketsAnalyzed { get; init; }
    public double? AveragePredictedSatisfaction { get; init; }
    public int LowSatisfactionTickets { get; init; }
    public double? LowSatisfactionRate { get; init; }
    public int AtRiskTickets { get; init; }
    public double? MeanSatisfactionGap { get; init; }
    public string Trend { get; init; } = "InsufficientData";
}

public sealed class SatisfactionDistributionItem
{
    public string Level { get; init; } = string.Empty;
    public int Count { get; init; }
    public double? Percentage { get; init; }
}

public sealed class SatisfactionGroupItem
{
    public string Name { get; init; } = string.Empty;
    public int AnalyzedTickets { get; init; }
    public double? AveragePredictedSatisfaction { get; init; }
    public int LowSatisfactionTickets { get; init; }
    public double? LowSatisfactionRate { get; init; }
}

public sealed class SatisfactionTrendPoint
{
    public string Period { get; init; } = string.Empty;
    public double? ActualSatisfaction { get; init; }
    public double? AveragePredictedSatisfaction { get; init; }
}

public sealed class SatisfactionScoreBucket
{
    public string Label { get; init; } = string.Empty;
    public int Count { get; init; }
    public double? Percentage { get; init; }
}

public sealed class SatisfactionPriorityCell
{
    public string SatisfactionLevel { get; init; } = string.Empty;
    public string Priority { get; init; } = string.Empty;
    public int Count { get; init; }
}

public sealed class SatisfactionRiskTicketPage
{
    public IReadOnlyList<SatisfactionTicketItem> Items { get; init; } = Array.Empty<SatisfactionTicketItem>();
    public int TotalCount { get; init; }
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalPages { get; init; }
}

public sealed class SatisfactionTicketItem
{
    public int TicketId { get; init; }
    public string TicketReference { get; init; } = string.Empty;
    public DateTime? Date { get; init; }
    public string Client { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Agent { get; init; } = string.Empty;
    public string Priority { get; init; } = string.Empty;
    public double? PredictedSatisfaction { get; init; }
    public string SatisfactionLevel { get; init; } = string.Empty;
    public double Threshold { get; init; } = SatisfactionBusinessRules.LowSatisfactionThreshold;
    public double? DistanceToThreshold { get; init; }
    public double? ActualSatisfaction { get; init; }
}

public sealed class SatisfactionTicketQuery
{
    public string? DashboardRunId { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = SatisfactionBusinessRules.DefaultPageSize;
    public string? Search { get; init; }
    public string? SatisfactionLevel { get; init; }
    public string? Category { get; init; }
    public string? Agent { get; init; }
    public string? Priority { get; init; }
    public string Sort { get; init; } = SatisfactionBusinessRules.DefaultSort;
    public string SortDirection { get; init; } = SatisfactionBusinessRules.DefaultSortDirection;
}

public sealed class SatisfactionModelPerformance
{
    public double? Mae { get; init; }
    public double? Rmse { get; init; }
    public double? R2 { get; init; }
    public long? ValidationSamples { get; init; }
    public double? Mse { get; init; }
}

public sealed class SatisfactionHistoryPoint
{
    public string Period { get; init; } = string.Empty;
    public double? Actual { get; init; }
    public double? Predicted { get; init; }
    public int ActualCount { get; init; }
    public int PredictedCount { get; init; }
}

public sealed class SatisfactionPartialMonthObservationDto
{
    public string Month { get; init; } = string.Empty;
    public bool IsAvailable { get; init; }
    public string? UnavailableReason { get; init; }
    public double? Average { get; init; }
    public int Count { get; init; }
    public DateTime AsOfUtc { get; init; }
}

public sealed class SatisfactionRecordedScoreBucket
{
    public int Note { get; init; }
    public int Count { get; init; }
    public double Percentage { get; init; }
}
