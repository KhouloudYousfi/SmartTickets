namespace SmartTickets.Core.DTOs.SlaPrediction;

using SmartTickets.Core.DTOs;

public sealed class SlaPredictionDashboardResponse
{
    public string? DashboardRunId { get; init; }
    public DateTime DashboardAsOfUtc { get; init; }
    public int TotalEligible { get; init; }
    public int SuccessfulPredictions { get; init; }
    public int FailedPredictions { get; init; }
    public int OpenPopulationCount => TotalEligible;
    public int FutureSupportedPredictionCount => SuccessfulPredictions;
    public int PredictionFailureCount => FailedPredictions;
    public int AlreadyOverdueTickets { get; init; }
    public int OutOfDomainTickets { get; init; }
    public bool IsPopulationConsistent =>
        OpenPopulationCount == FutureSupportedPredictionCount
            + AlreadyOverdueTickets
            + OutOfDomainTickets
            + PredictionFailureCount;
    public bool IsPartialResult { get; init; }
    public SlaPredictionKpis Kpis { get; init; } = new();
    public IReadOnlyList<SlaRiskDistributionItem> RiskDistribution { get; init; } = Array.Empty<SlaRiskDistributionItem>();
    public IReadOnlyList<SlaRiskGroupItem> RiskByCategory { get; init; } = Array.Empty<SlaRiskGroupItem>();
    public IReadOnlyList<SlaRiskGroupItem> RiskByAgent { get; init; } = Array.Empty<SlaRiskGroupItem>();
    public SlaRiskTrendResponse RiskTrend { get; init; } = new();
    public MonthlyForecastDto MonthlyForecast { get; init; } = new();
    public IReadOnlyList<SlaProbabilityBucket> ProbabilityDistribution { get; init; } = Array.Empty<SlaProbabilityBucket>();
    public IReadOnlyList<SlaRiskPriorityCell> RiskByPriority { get; init; } = Array.Empty<SlaRiskPriorityCell>();
    public SlaRiskTicketPage RiskTickets { get; init; } = new();
    public SlaRiskTicketPage OverdueTickets { get; init; } = new();
    public SlaModelPerformance? ModelPerformance { get; init; }
}

public sealed class CriticalPriorityNotificationsResponse
{
    public DateTimeOffset WeekStartUtc { get; init; }
    public IReadOnlyList<CriticalPriorityNotificationTicket> Tickets { get; init; } = Array.Empty<CriticalPriorityNotificationTicket>();
}

public sealed class CriticalPriorityNotificationTicket
{
    public int TicketId { get; init; }
    public string Reference { get; init; } = string.Empty;
    public string TicketTitle { get; init; } = string.Empty;
    public DateTime CreatedAt { get; init; }
    public string Client { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Priority { get; init; } = string.Empty;
    public string Agent { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
}

public sealed class SlaPredictionKpis
{
    public int TicketsAnalyzed { get; init; }
    public int HighOrCriticalRiskTickets { get; init; }
    public double? HighOrCriticalRiskPercentage { get; init; }
    public int CriticalRiskTickets { get; init; }
    public double? AverageRiskProbability { get; init; }
    public double? HistoricalSlaCompliancePercentage { get; init; }
    public string Trend { get; init; } = "InsufficientData";
}

public sealed class SlaRiskDistributionItem
{
    public string RiskLevel { get; init; } = string.Empty;
    public int Count { get; init; }
    public double? Percentage { get; init; }
}

public sealed class SlaRiskGroupItem
{
    public string Name { get; init; } = string.Empty;
    public int AnalyzedTickets { get; init; }
    public int HighOrCriticalTickets { get; init; }
    public double? RiskRate { get; init; }
    public bool IsSmallSample { get; init; }
}

public sealed class SlaProbabilityBucket
{
    public int LowerBoundPercentage { get; init; }
    public int UpperBoundPercentage { get; init; }
    public int Count { get; init; }
    public double? Percentage { get; init; }
}

public sealed class SlaRiskPriorityCell
{
    public string RiskLevel { get; init; } = string.Empty;
    public string Priority { get; init; } = string.Empty;
    public int Count { get; init; }
}

public sealed class SlaRiskTrendResponse
{
    public string CurrentMonth { get; init; } = string.Empty;
    public IReadOnlyList<SlaRiskTrendPoint> Points { get; init; } = Array.Empty<SlaRiskTrendPoint>();
    public double? CurrentRisk { get; init; }
    public double? RecentHistoricalAverage { get; init; }
    public double? DeltaPoints { get; init; }
    public string Trend { get; init; } = "InsufficientData";
}

public sealed class SlaRiskTrendPoint
{
    public string Month { get; init; } = string.Empty;
    public string DataType { get; init; } = string.Empty;
    public double? RiskPercentage { get; init; }
    public int? ValidTickets { get; init; }
    public int? BreachedTickets { get; init; }
    public int? CompliantTickets { get; init; }
    public int? EligibleTickets { get; init; }
    public int? AnalyzedTickets { get; init; }
    public int? PredictedRiskTickets { get; init; }
    public int? PredictionFailures { get; init; }
}

public sealed class SlaRiskTicketPage
{
    public IReadOnlyList<SlaRiskTicketItem> Items { get; init; } = Array.Empty<SlaRiskTicketItem>();
    public int TotalCount { get; init; }
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalPages { get; init; }
}

public sealed class SlaRiskTicketItem
{
    public int TicketId { get; init; }
    public string TicketTitle { get; init; } = string.Empty;
    public DateTime? CreatedAt { get; init; }
    public string Client { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Priority { get; init; } = string.Empty;
    public string Agent { get; init; } = string.Empty;
    public string OperationalStatus { get; init; } = "FUTURE_BREACH_RISK";
    public double? ActualDurationMinutes { get; init; }
    public bool? SlaBreachObserved { get; init; }
    public double? SlaDurationMinutes { get; init; }
    public DateTime? SlaDeadline { get; init; }
    public double? OverdueMinutes { get; init; }
    public string RiskLevel { get; init; } = string.Empty;
    public double? RiskProbability { get; init; }
    public bool? SlaBreachPredicted { get; init; }
}

public sealed class SlaRiskTicketQuery
{
    public string? DashboardRunId { get; init; }
    public int Page { get; init; } = 1;
    public int OverduePage { get; init; } = 1;
    public int PageSize { get; init; } = 20;
    public string? Search { get; init; }
    public string? RiskLevel { get; init; }
    public string? Category { get; init; }
    public string? Agent { get; init; }
    public string? Priority { get; init; }
    public double? MinimumProbability { get; init; }
    public string SortBy { get; init; } = "probability";
    public string SortDirection { get; init; } = "desc";
}

public sealed class SlaModelPerformance
{
    public double? F1Score { get; init; }
    public double? Precision { get; init; }
    public double? Recall { get; init; }
    public double? RocAuc { get; init; }
    public double? DecisionThreshold { get; init; }
    public long? TrueNegative { get; init; }
    public long? FalsePositive { get; init; }
    public long? FalseNegative { get; init; }
    public long? TruePositive { get; init; }
}
