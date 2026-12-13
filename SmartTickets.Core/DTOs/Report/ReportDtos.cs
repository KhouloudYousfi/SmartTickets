using SmartTickets.Core.Enums;

namespace SmartTickets.Core.DTOs.Report;

public sealed class ReportRequestDto
{
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }
    public string? TimeZone { get; init; }
    public TicketStatus[]? Status { get; init; }
    public TicketPriority[]? Priority { get; init; }
    public TicketCategory[]? Category { get; init; }
    public int? AgentId { get; init; }
    public int RiskTicketPage { get; init; } = 1;
    public int RiskTicketPageSize { get; init; } = 100;
    public string? RiskTicketSearch { get; init; }
    public string? ReportRunId { get; init; }
}

public sealed class ReportResolutionTrendData
{
    public required int Year { get; init; }
    public required int Month { get; init; }
    public required int Count { get; init; }
    public required double AverageMinutes { get; init; }
    public required double MedianMinutes { get; init; }
}

public sealed class ReportHistoricalSlaTrendData
{
    public required int Year { get; init; }
    public required int Month { get; init; }
    public required int EligibleCount { get; init; }
    public required int CompliantCount { get; init; }
    public required int BreachedCount { get; init; }
}

public sealed class ReportResponseDto
{
    public ReportMetadataDto Metadata { get; init; } = new();
    public ReportScopeDto Scopes { get; init; } = new();
    public ReportExecutiveSummaryContextDto ExecutiveSummaryContext { get; init; } = new();
    public ReportKpisDto Kpis { get; init; } = new();
    public ReportPerformanceDto Performance { get; init; } = new();
    public ReportResolutionDto Resolution { get; init; } = new();
    public ReportWorkloadDto Workload { get; init; } = new();
    public ReportSlaDto Sla { get; init; } = new();
    public ReportSatisfactionDto Satisfaction { get; init; } = new();
    public ReportPredictiveSlaDto PredictiveSla { get; init; } = new();
    public ReportPredictiveSatisfactionDto PredictiveSatisfaction { get; init; } = new();
    public ReportModelMetricsDto ModelMetrics { get; init; } = new();
    public ReportTopsisDto Topsis { get; init; } = new();
    public List<ReportContributionDto> Contributions { get; init; } = new();
    public ReportTrendsDto Trends { get; init; } = new();
    public List<ReportDataQualityDto> DataQuality { get; init; } = new();
    public ReportCrossDomainDto CrossDomain { get; init; } = new();
    public ReportActivityDto Activity { get; init; } = new();
    public ReportSlaIntelligenceDto SlaIntelligence { get; init; } = new();
    public ReportSatisfactionAnalyticsDto SatisfactionAnalytics { get; init; } = new();
    public List<ReportInsightDto> Insights { get; init; } = new();
    public List<ReportFindingDto> Findings { get; init; } = new();
    public List<ReportRecommendationDto> CanonicalRecommendations { get; init; } = new();
    public List<ReportPolicyBlockedRecommendationDto> PolicyBlockedRecommendations { get; init; } = new();
    public List<ReportActionPlanItemDto> CanonicalActionPlan { get; init; } = new();
    public List<ReportAlertDto> Alerts { get; init; } = new();
    public List<ReportRecommendationDto> Recommendations { get; init; } = new();
    public List<ReportActionPlanItemDto> ActionPlan { get; init; } = new();
    public ReportNarrativeContextDto NarrativeContext { get; set; } = new();
}

public sealed class ReportScopeDto
{
    public string AnalyticsScope { get; init; } = "FILTERED_CREATION_POPULATION";
    public string PredictiveScope { get; init; } = "CURRENT_SLA_ELIGIBLE_PREDICTIVE_TICKETS";
    public string SatisfactionPredictiveScope { get; init; } = "CURRENT_PREDICTED_SATISFACTION_POPULATION";
    public DateTime? PredictiveAsOf { get; init; }
    public ReportFiltersDto AppliedFilters { get; init; } = new();
    public List<string> IgnoredPredictiveFilters { get; init; } = new();
}

public sealed class ReportMetadataDto
{
    public DateTime GeneratedAt { get; init; }
    public DateTime ReferenceTime { get; init; }
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }
    public string TimeZone { get; init; } = "UTC";
    public string DataScope { get; init; } = "REPORT_SNAPSHOT";
    public ReportFiltersDto Filters { get; init; } = new();
    public ReportModelVersionsDto ModelVersions { get; init; } = new();
}

public sealed class ReportFiltersDto
{
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }
    public TicketStatus[]? Status { get; init; }
    public TicketPriority[]? Priority { get; init; }
    public TicketCategory[]? Category { get; init; }
    public int? AgentId { get; init; }
}

public sealed class ReportModelVersionsDto
{
    public string? Sla { get; init; }
    public string? Satisfaction { get; init; }
}

public sealed class ReportModelMetricsDto
{
    public string Qualification { get; init; } = "VALIDATION_DEVELOPMENT_METRICS";
    public ReportSlaRiskMetricsDto SlaRisk { get; init; } = new();
    public ReportSatisfactionMetricsDto Satisfaction { get; init; } = new();
}

public sealed class ReportSlaRiskMetricsDto
{
    public double? F1 { get; init; }
    public double? Precision { get; init; }
    public double? Recall { get; init; }
    public double? RocAuc { get; init; }
    public double? BrierScore { get; init; }
    public double? DecisionThreshold { get; init; }
    public string? ModelVersion { get; init; }
    public string? Algorithm { get; init; }
    public string? EvaluationSet { get; init; }
    public string? FinalTestStatus { get; init; }
}

public sealed class ReportSatisfactionMetricsDto
{
    public double? Mae { get; init; }
    public double? Rmse { get; init; }
    public double? R2 { get; init; }
    public string? ModelVersion { get; init; }
    public string? Algorithm { get; init; }
    public string? EvaluationSet { get; init; }
    public string? FinalTestStatus { get; init; }
}

public sealed class ReportTopsisDto
{
    public string Scope { get; init; } = "CURRENT_OPEN_TICKETS";
    public int TotalPopulation { get; init; }
    public int EligibleForRanking { get; init; }
    public int ExcludedCount { get; init; }
    public List<string> AppliedFilters { get; init; } = new();
    public List<string> IgnoredFilters { get; init; } = new();
    public DateTime? PredictiveAsOf { get; init; }
    public ReportTopsisExclusionDto Exclusions { get; init; } = new();
    public List<ReportTopsisItemDto> Rankings { get; init; } = new();
    public List<ReportTopsisUnrankedTicketDto> UnrankedTickets { get; init; } = new();
}

public sealed class ReportTopsisExclusionDto
{
    public int SlaUnavailable { get; init; }
    public int SatisfactionUnavailable { get; init; }
    public int InvalidSlaProbability { get; init; }
    public int InvalidSatisfactionScore { get; init; }
    public int? EstimatedDurationUnavailable { get; init; }
}

public sealed class ReportTopsisUnrankedTicketDto
{
    public int TicketId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Client { get; init; } = string.Empty;
    public string Priority { get; init; } = string.Empty;
    public string Reason { get; init; } = string.Empty;
}

public sealed class ReportTopsisItemDto
{
    public int TicketId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Client { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Priority { get; init; } = string.Empty;
    public int Rank { get; init; }
    public double ProximityCoefficient { get; init; }
    public double SlaRisk { get; init; }
    public double PredictedSatisfaction { get; init; }
    public double EstimatedDurationMinutes { get; init; }
    public bool SlaPredictionAvailable { get; init; }
    public bool SatisfactionPredictionAvailable { get; init; }
}

public sealed class ReportExecutiveSummaryContextDto
{
    public string DataStatus { get; init; } = "DATA_ONLY";
    public string SourceId { get; init; } = "report.executive-summary";
    public List<string> EvidenceIds { get; init; } = new();
    public string Status { get; init; } = "AVAILABLE";
    public string DataNature { get; init; } = "DERIVED";
    public List<string> KeyFactIds { get; init; } = new();
}

public sealed class ReportKpisDto
{
    public int TotalTickets { get; init; }
    public int ActiveTickets { get; init; }
    public int ClosedTickets { get; init; }
    public double? ClosureRate { get; init; }
    public List<ReportKpiDto> Items { get; init; } = new();
    public ReportKpiValueDto? Volume { get; init; }
    public ReportKpiValueDto? Backlog { get; init; }
    public ReportKpiValueDto? Resolution { get; init; }
    public ReportKpiValueDto? SlaRisk { get; init; }
    public ReportKpiValueDto? Satisfaction { get; init; }
}

public sealed class ReportKpiDto
{
    public string Key { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public double? Value { get; init; }
    public string Unit { get; init; } = string.Empty;
    public double? PreviousValue { get; init; }
    public double? AbsoluteChange { get; init; }
    public double? RelativeChangePercent { get; init; }
    public string Direction { get; init; } = "NO_COMPARISON";
    public int? Numerator { get; init; }
    public int PopulationCount { get; init; }
    public string DataQualityStatus { get; init; } = "VALID";
}

public sealed class ReportKpiValueDto
{
    public string Metric { get; init; } = string.Empty;
    public double? Value { get; init; }
    public string Unit { get; init; } = string.Empty;
    public double? PreviousValue { get; init; }
    public double? AbsoluteChange { get; init; }
    public double? RelativeChange { get; init; }
    public string? Direction { get; init; }
    public string Reliability { get; init; } = "NOT_COMPUTED";
    public string? Evidence { get; init; }
}

public sealed class ReportPerformanceDto
{
    public List<ReportPeriodValueDto> Periods { get; init; } = new();
    public List<ReportResolutionTrendDto> ResolutionTrends { get; init; } = new();
}

public sealed class ReportActivityDto
{
    public string DataNature { get; init; } = "DERIVED";
    public string Status { get; init; } = "AVAILABLE";
    public List<ReportActivityTrendDto> Trends { get; init; } = new();
}

public sealed class ReportActivityTrendDto
{
    public string Period { get; init; } = string.Empty;
    public int CreatedCount { get; init; }
    public int ClosedCount { get; init; }
    public int? ActiveCount { get; init; }
    public string DataNature { get; init; } = "OBSERVED";
    public string Status { get; init; } = "AVAILABLE";
}

public sealed class ReportResolutionTrendDto
{
    public string Period { get; init; } = string.Empty;
    public int TicketCount { get; init; }
    public double? AverageResolutionMinutes { get; init; }
    public double? MedianResolutionMinutes { get; init; }
    public string DataNature { get; init; } = "DERIVED";
    public string Status { get; init; } = "AVAILABLE";
}

public sealed class ReportPeriodValueDto
{
    public string Period { get; init; } = string.Empty;
    public int CreatedCount { get; init; }
    /// <summary>
    /// Number of tickets from the filtered population whose closure date is in this month.
    /// </summary>
    public int ClosedCount { get; init; }
}

public sealed class ReportResolutionDto
{
    public int ClosedCount { get; init; }
    public int ValidDurationCount { get; init; }
    public double? AverageMinutes { get; init; }
    public double? MedianMinutes { get; init; }
    public double? P25Minutes { get; init; }
    public double? P75Minutes { get; init; }
    public double? P90Minutes { get; init; }
}

public sealed class ReportWorkloadDto
{
    public List<ReportAgentWorkloadDto> Agents { get; init; } = new();
}

public sealed class ReportAgentWorkloadDto
{
    public int? AgentId { get; init; }
    public string Label { get; init; } = string.Empty;
    public int ActiveTickets { get; init; }
    public int ClosedTickets { get; init; }
    public double? LoadShare { get; init; }
    public double? MedianLoad { get; init; }
    public double? RelativeLoad { get; init; }
}

public sealed class ReportSlaDto
{
    public int CompliantCount { get; init; }
    public int BreachedCount { get; init; }
    public int TotalEligibleTickets { get; init; }
    public double? ComplianceRate { get; init; }
    public int MissingThresholdCount { get; init; }
    public int InvalidThresholdCount { get; init; }
    public int PredictedTickets { get; init; }
    public int NotPredictedTickets { get; init; }
    public int LowRiskCount { get; init; }
    public int ModerateRiskCount { get; init; }
    public int HighRiskCount { get; init; }
    public int CriticalRiskCount { get; init; }
    public double? Coverage { get; init; }
    public string? ModelVersion { get; init; }
    public DateTime? GeneratedAt { get; init; }
    public double? BreachRate { get; init; }
    public List<ReportHistoricalSlaTrendDto> HistoricalTrends { get; init; } = new();
}

public sealed class ReportSlaIntelligenceDto
{
    public string HistoricalStatus { get; init; } = "OBSERVED";
    public string CurrentStatus { get; init; } = "PREDICTED";
    public string HistoricalMlStatus { get; init; } = "NOT_AVAILABLE";
}

public sealed class ReportHistoricalSlaTrendDto
{
    public string Period { get; init; } = string.Empty;
    public int EligibleCount { get; init; }
    public int CompliantCount { get; init; }
    public int BreachedCount { get; init; }
    public double? ComplianceRate { get; init; }
    public double? BreachRate { get; init; }
    public string DataNature { get; init; } = "DERIVED";
    public string Status { get; init; } = "NOT_AVAILABLE";
}

public sealed class ReportSatisfactionDto
{
    public ReportRealSatisfactionDto Real { get; init; } = new();
    public ReportPredictedSatisfactionDto Predicted { get; init; } = new();
}

public sealed class ReportRealSatisfactionDto
{
    /// <summary>Number of closed tickets with a recorded satisfaction note.</summary>
    public int Population { get; init; }
    /// <summary>Count of recorded notes used by the historical satisfaction metrics.</summary>
    public int NoteCount { get; init; }
    public double? Average { get; init; }
    public double? Median { get; init; }
    public double? Coverage { get; init; }
    public List<ReportSatisfactionDistributionDto> Distribution { get; init; } = new();
}

public sealed class ReportSatisfactionDistributionDto
{
    public int Note { get; init; }
    public int Count { get; init; }
    public double Share { get; init; }
}

public sealed class ReportPredictedSatisfactionDto
{
    public int Population { get; init; }
    public int PredictedCount { get; init; }
    public int NotPredictedCount { get; init; }
    public double? Average { get; init; }
    public double? Coverage { get; init; }
    public string? ModelVersion { get; init; }
    public List<ReportSatisfactionGroupDto> ByCategory { get; init; } = new();
    public List<ReportSatisfactionGroupDto> ByAgent { get; init; } = new();
}

public sealed class ReportSatisfactionAnalyticsDto
{
    public string RealPopulation { get; init; } = "REAL_SATISFACTION_POPULATION";
    public string PredictedPopulation { get; init; } = "CURRENT_PREDICTED_SATISFACTION_POPULATION";
    public string HistoricalPredictedStatus { get; init; } = "NOT_AVAILABLE";
}

public sealed class ReportSatisfactionGroupDto
{
    public int? CategoryId { get; init; }
    public string? CategoryLabel { get; init; }
    public int? AgentId { get; init; }
    public string AgentLabel { get; init; } = string.Empty;
    public int PopulationCount { get; init; }
    public int PredictedCount { get; init; }
    public int PredictionsFailed { get; init; }
    public double? AveragePredictedScore { get; init; }
    public int UnfavorableCount { get; init; }
    public double? UnfavorableRate { get; init; }
    public string DataNature { get; init; } = "DERIVED";
    public string Status { get; init; } = "AVAILABLE";
}

public sealed class ReportPredictiveSlaDto
{
    public int PopulationTotal { get; init; }
    public int PopulationEligible { get; init; }
    public int AlreadyOverdueCount { get; init; }
    public int OutOfDomainCount { get; init; }
    public int MissingThresholdCount { get; init; }
    public int ZeroThresholdCount { get; init; }
    public int NegativeThresholdCount { get; init; }
    public int PredictionsSucceeded { get; init; }
    public int PredictionsFailed { get; init; }
    public double? Coverage { get; init; }
    public int RiskCount { get; init; }
    public double? RiskRate { get; init; }
    public Dictionary<string, int> RiskDistribution { get; init; } = new(StringComparer.Ordinal);
    public DateTime? PredictiveAsOf { get; init; }
    public string? ModelVersion { get; init; }
    public string RiskDefinition { get; init; } = "SLA_PREDICTED_VERDICT_TRUE";
    public List<string> RiskLevels { get; init; } = new() { "Eleve", "Critique" };
    public int CriticalCount { get; init; }
    public int CriticalRiskCount { get; init; }
    public double? AverageProbability { get; init; }
    public List<ReportSlaRiskGroupDto> ByCategory { get; init; } = new();
    public List<ReportSlaRiskGroupDto> ByAgent { get; init; } = new();
    public List<ReportProbabilityBucketDto> ProbabilityBuckets { get; init; } = new();
    public List<ReportSlaPriorityCellDto> PriorityHeatmap { get; init; } = new();
    public List<ReportSlaRiskTicketDto> RiskTickets { get; init; } = new();
    public int RiskTicketTotalCount { get; init; }
    public int RiskTicketPage { get; init; } = 1;
    public int RiskTicketPageSize { get; init; } = 100;
    public string? ReportRunId { get; init; }
}

public sealed class ReportSlaRiskGroupDto
{
    public int? CategoryId { get; init; }
    public string? CategoryLabel { get; init; }
    public int? AgentId { get; init; }
    public string AgentLabel { get; init; } = string.Empty;
    public int PopulationCount { get; init; }
    public int PredictedCount { get; init; }
    public int Low { get; init; }
    public int Moderate { get; init; }
    public int High { get; init; }
    public int Critical { get; init; }
    public int RiskCount { get; init; }
    public double? RiskRate { get; init; }
    public double? AverageProbability { get; init; }
    public string DataNature { get; init; } = "DERIVED";
    public string Status { get; init; } = "AVAILABLE";
}

public sealed class ReportProbabilityBucketDto
{
    public string Label { get; init; } = string.Empty;
    public double MinProbability { get; init; }
    public double MaxProbability { get; init; }
    public int Count { get; init; }
    public double? Percentage { get; init; }
    public string DataNature { get; init; } = "DERIVED";
    public string Status { get; init; } = "AVAILABLE";
}

public sealed class ReportSlaPriorityCellDto
{
    public string RiskLevel { get; init; } = string.Empty;
    public string Priority { get; init; } = string.Empty;
    public int Count { get; init; }
    public double? Percentage { get; init; }
    public string DataNature { get; init; } = "DERIVED";
    public string Status { get; init; } = "AVAILABLE";
}

public sealed class ReportSlaRiskTicketDto
{
    public int TicketId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Client { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Agent { get; init; } = string.Empty;
    public string Priority { get; init; } = string.Empty;
    public double Probability { get; init; }
    public string RiskLevel { get; init; } = string.Empty;
    public DateTime SlaTarget { get; init; }
    public string DataNature { get; init; } = "DERIVED";
    public string PredictionStatus { get; init; } = "AVAILABLE";
}

public sealed class ReportPredictiveSatisfactionDto
{
    public int PopulationTotal { get; init; }
    public int PopulationEligible { get; init; }
    public int PredictionsSucceeded { get; init; }
    public int PredictionsFailed { get; init; }
    public double? Coverage { get; init; }
    public double? AveragePredictedScore { get; init; }
    public Dictionary<string, int> Distribution { get; init; } = new(StringComparer.Ordinal);
    public int UnfavorableCount { get; init; }
    public double? UnfavorableRate { get; init; }
    public DateTime? PredictiveAsOf { get; init; }
    public string? ModelVersion { get; init; }
    public List<ReportSatisfactionGroupDto> ByCategory { get; init; } = new();
    public List<ReportSatisfactionGroupDto> ByAgent { get; init; } = new();
}

public sealed class ReportCrossDomainDto
{
    public string Status { get; init; } = "UNAVAILABLE";
    public string Reason { get; init; } = "Les populations analytiques et prédictives couvrent des périmètres temporels différents.";
    public ReportCrossDomainStatusDto Sla { get; init; } = new();
    public ReportCrossDomainStatusDto Satisfaction { get; init; } = new();
}

public sealed class ReportCrossDomainStatusDto
{
    public string Status { get; init; } = "UNAVAILABLE";
    public string Reason { get; init; } = "Les populations analytiques et prédictives couvrent des périmètres temporels différents.";
}

public sealed class ReportInsightDto
{
    public string Id { get; init; } = string.Empty;
    public string Family { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Priority { get; init; } = "LOW";
    public string Evidence { get; init; } = string.Empty;
    public string Population { get; init; } = string.Empty;
    public double? CurrentValue { get; init; }
    public double? PreviousValue { get; init; }
    public double? Change { get; init; }
    public string Severity { get; init; } = "INFO";
    public string Statement { get; init; } = string.Empty;
    public string Metric { get; init; } = string.Empty;
    public double? Value => CurrentValue;
    public string Unit { get; init; } = string.Empty;
    public string Period { get; init; } = string.Empty;
    public string SourceSection { get; init; } = string.Empty;
    public string SourceId { get; init; } = string.Empty;
    public List<string> EvidenceIds { get; init; } = new();
    public string DataNature { get; init; } = "OBSERVED";
    public string Status { get; init; } = "AVAILABLE";
    public string SemanticCategory { get; init; } = string.Empty;
    public string FindingType { get; init; } = string.Empty;
    public int PopulationCount { get; init; }
    public int NoteCount { get; init; }
    public int Numerator { get; init; }
    public int CompliantCount { get; init; }
    public double? Rate { get; init; }
    public int SecondaryCount { get; init; }
    public string Category { get; init; } = string.Empty;
    public double? AverageMinutes { get; init; }
    public double? MedianMinutes { get; init; }
    public double? P25Minutes { get; init; }
    public double? P75Minutes { get; init; }
    public double? P90Minutes { get; init; }
    public DateTime? PredictiveAsOf { get; init; }
    public string FindingState { get; init; } = string.Empty;
}

public sealed class ReportAlertDto
{
    public string Id { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Severity { get; init; } = "INFO";
    public string Category { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public string Reason { get; init; } = string.Empty;
    public string Evidence { get; init; } = string.Empty;
    public string Metric { get; init; } = string.Empty;
    public double? CurrentValue { get; init; }
    public double? Threshold { get; init; }
    public string ThresholdType { get; init; } = "ALERT_TRIGGER_THRESHOLD";
    public string Source { get; init; } = string.Empty;
    public string DataNature { get; init; } = "OBSERVED";
    public int AffectedPopulation { get; init; }
    public string RecommendedAction { get; init; } = string.Empty;
    public string SourceId { get; init; } = string.Empty;
    public List<string> EvidenceIds { get; init; } = new();
    public string Status { get; init; } = "AVAILABLE";
}

public sealed class ReportRecommendationDto
{
    public const string HumanReviewClass = "HUMAN_REVIEW";
    public const string OperationalClass = "OPERATIONAL";

    public string Id { get; init; } = string.Empty;
    public string FindingId { get; init; } = string.Empty;
    public string InsightId { get; init; } = string.Empty;
    public string Origin { get; init; } = string.Empty;
    public string Priority { get; init; } = "LOW";
    public string Evidence { get; init; } = string.Empty;
    public string Action { get; init; } = string.Empty;
    public string Objective { get; init; } = string.Empty;
    public string MetricToMonitor { get; init; } = string.Empty;
    public string? SourceAlertId { get; init; }
    public string Title => Action;
    public string Problem => Evidence;
    public string Rationale => Objective;
    public List<string> SourceInsightIds { get; init; } = new();
    public List<string> SourceAlertIds { get; init; } = new();
    public List<string> SourceKpiIds { get; init; } = new();
    public List<string> EvidenceIds { get; init; } = new();
    public string SourceId { get; init; } = string.Empty;
    public string DataNature { get; init; } = "DERIVED";
    public string SourceDataNature { get; init; } = "DERIVED";
    public string Status { get; init; } = "AVAILABLE";
    public string State { get; init; } = "AVAILABLE";
    public string StatusReason { get; init; } = string.Empty;
    public string RecommendationClass { get; init; } = string.Empty;
    public string Owner { get; init; } = string.Empty;
    public string Horizon { get; init; } = string.Empty;
    public string FindingType { get; init; } = string.Empty;
    public string RecommendationState { get; init; } = string.Empty;
    public string ActionPlanState { get; init; } = string.Empty;
}

public sealed class ReportPolicyBlockedRecommendationDto
{
    public string Id { get; init; } = string.Empty;
    public string FindingId { get; init; } = string.Empty;
    public string FindingType { get; init; } = string.Empty;
    public string RecommendationState { get; init; } = string.Empty;
    public string ActionPlanState { get; init; } = string.Empty;
    public string Status { get; init; } = "NOT_AUTHORIZED";
    public string StatusReason { get; init; } = string.Empty;
    public List<string> UnresolvedPolicyIds { get; init; } = new();
    public List<string> EvidenceIds { get; init; } = new();
    public List<string> SourceInsightIds { get; init; } = new();
    public List<string> SourceAlertIds { get; init; } = new();
    public string SourceId { get; init; } = string.Empty;
}

public sealed class ReportActionPlanItemDto
{
    public string Id { get; init; } = string.Empty;
    public string FindingId { get; init; } = string.Empty;
    public string RecommendationId { get; init; } = string.Empty;
    public string Origin { get; init; } = string.Empty;
    public string Priority { get; init; } = "LOW";
    public string Issue { get; init; } = string.Empty;
    public string Evidence { get; init; } = string.Empty;
    public string RecommendedAction { get; init; } = string.Empty;
    public string Objective { get; init; } = string.Empty;
    public string MetricToMonitor { get; init; } = string.Empty;
    public string Title => Issue;
    public string Problem => Issue;
    public string Action => RecommendedAction;
    public string Metric => MetricToMonitor;
    public List<string> SourceRecommendationIds { get; init; } = new();
    public List<string> SourceInsightIds { get; init; } = new();
    public List<string> SourceAlertIds { get; init; } = new();
    public List<string> EvidenceIds { get; init; } = new();
    public string SourceId { get; init; } = string.Empty;
    public string DataNature { get; init; } = "DERIVED";
    public string SourceDataNature { get; init; } = "DERIVED";
    public string Status { get; init; } = "AVAILABLE";
    public string State { get; init; } = "AVAILABLE";
    public string StatusReason { get; init; } = string.Empty;
    public string Owner { get; init; } = string.Empty;
    public string Horizon { get; init; } = string.Empty;
    public string ActionPlanState { get; init; } = string.Empty;
}

public sealed class ReportFindingDto
{
    public string Id { get; init; } = string.Empty;
    public string SourceFactId { get; init; } = string.Empty;
    public string Statement { get; init; } = string.Empty;
    public string Status { get; init; } = "NOT_AUTHORIZED";
    public string State { get; init; } = "NOT_AUTHORIZED";
    public string StatusReason { get; init; } = string.Empty;
    public List<string> RequiredPolicies { get; init; } = new();
    public string DataNature { get; init; } = "DERIVED";
    public string SourceId { get; init; } = string.Empty;
    public List<string> EvidenceIds { get; init; } = new();
    public string Title { get; init; } = string.Empty;
    public string SemanticCategory { get; init; } = string.Empty;
    public string FindingType { get; init; } = string.Empty;
    public string Population { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public int PopulationCount { get; init; }
    public int NoteCount { get; init; }
    public int Numerator { get; init; }
    public int CompliantCount { get; init; }
    public int SecondaryCount { get; init; }
    public double? Rate { get; init; }
    public string Comparison { get; init; } = string.Empty;
    public string Interpretation { get; init; } = string.Empty;
    public string Limitation { get; init; } = string.Empty;
    public string MetricToMonitor { get; init; } = string.Empty;
    public double? AverageMinutes { get; init; }
    public double? MedianMinutes { get; init; }
    public double? P25Minutes { get; init; }
    public double? P75Minutes { get; init; }
    public double? P90Minutes { get; init; }
    public DateTime? PredictiveAsOf { get; init; }
    public DateTime? HistoricalPeriodFrom { get; init; }
    public DateTime? HistoricalPeriodTo { get; init; }
    public string PopulationLabel { get; init; } = string.Empty;
    public string FindingState { get; init; } = string.Empty;
}

public sealed class ReportNarrativeEvidenceDto
{
    public string EvidenceId { get; init; } = string.Empty;
    public string SourceType { get; init; } = string.Empty;
    public string SourceId { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public double? Value { get; init; }
    public string Unit { get; init; } = string.Empty;
    public string DataNature { get; init; } = string.Empty;
    public string Population { get; init; } = string.Empty;
    public string Period { get; init; } = string.Empty;
    public string? Comparison { get; init; }
    public string Status { get; init; } = "AVAILABLE";
    public bool ClaimAllowed { get; init; }
}

public sealed class ReportNarrativeContextDto
{
    public ReportMetadataDto Metadata { get; init; } = new();
    public ReportExecutiveSummaryContextDto ExecutiveSummary { get; set; } = new();
    public DateTime? PredictiveAsOf { get; init; }
    public int PredictiveSlaPredictionsSucceeded { get; init; }
    public int PredictiveSatisfactionPredictionsSucceeded { get; init; }
    public List<ReportNarrativeSectionDto> Sections { get; init; } = new();
    public List<ReportNarrativePopulationDto> Populations { get; init; } = new();
    public List<ReportNarrativeKpiDto> Kpis { get; init; } = new();
    public List<ReportNarrativeChartDto> Charts { get; init; } = new();
    public List<ReportNarrativeTableDto> Tables { get; init; } = new();
    public List<ReportInsightDto> Insights { get; init; } = new();
    public List<ReportFindingDto> Findings { get; init; } = new();
    public List<ReportAlertDto> Alerts { get; init; } = new();
    public List<ReportRecommendationDto> Recommendations { get; init; } = new();
    public List<ReportActionPlanItemDto> ActionPlan { get; init; } = new();
    public ReportModelMetricsDto Models { get; init; } = new();
    public ReportTopsisDto Topsis { get; init; } = new();
    public List<ReportNarrativeLimitationDto> Limitations { get; init; } = new();
    public List<ReportNarrativeEvidenceDto> Evidence { get; init; } = new();
    public List<ReportNarrativeBlockDto> NarrativeBlocks { get; set; } = new();
}

public sealed class ReportNarrativeBlockDto
{
    public string BlockId { get; init; } = string.Empty;
    public string SectionId { get; init; } = string.Empty;
    public string Role { get; init; } = string.Empty;
    public string SemanticState { get; init; } = string.Empty;
    public string TemplateFamily { get; init; } = string.Empty;
    public string TemplateId { get; init; } = string.Empty;
    public Dictionary<string, string> Variables { get; init; } = new(StringComparer.Ordinal);
    public List<string> EvidenceReferences { get; init; } = new();
    public List<string> SourceFactIds { get; init; } = new();
    public string DataNature { get; init; } = "DERIVED";
    public string ClaimType { get; init; } = string.Empty;
    public string Status { get; init; } = "NOT_AVAILABLE";
    public string Priority { get; init; } = "NORMAL";
    public int Order { get; init; }
    public string RenderedText { get; init; } = string.Empty;
}

public sealed class ReportNarrativeSectionDto
{
    public string SectionId { get; init; } = string.Empty;
    public string SectionTitle { get; init; } = string.Empty;
    public string SectionPurpose { get; init; } = string.Empty;
    public string SourceId { get; init; } = string.Empty;
    public List<string> EvidenceIds { get; init; } = new();
    public string Status { get; init; } = "AVAILABLE";
    public string DataNature { get; init; } = "DERIVED";
}

public sealed class ReportNarrativePopulationDto
{
    public string PopulationType { get; init; } = string.Empty;
    public int PopulationCount { get; init; }
    public string DataNature { get; init; } = string.Empty;
    public int EligibleCount { get; init; }
    public int ExcludedCount { get; init; }
    public int OutOfDomainCount { get; init; }
    public double? Coverage { get; init; }
    public int Failures { get; init; }
}

public sealed class ReportNarrativeKpiDto
{
    public string KpiId { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public double? Value { get; init; }
    public int? Numerator { get; init; }
    public int PopulationCount { get; init; }
    public string Unit { get; init; } = string.Empty;
    public string Period { get; init; } = string.Empty;
    public string DataNature { get; init; } = string.Empty;
    public double? PreviousValue { get; init; }
    public string Status { get; init; } = "AVAILABLE";
    public string Source { get; init; } = string.Empty;
    public string SourceId { get; init; } = string.Empty;
    public List<string> EvidenceIds { get; init; } = new();
    public string InterpretationHint { get; init; } = string.Empty;
    public List<string> AllowedClaims { get; init; } = new();
    public List<string> ForbiddenClaims { get; init; } = new();
    public double? Change { get; init; }
}

public sealed class ReportNarrativeChartDto
{
    public string ChartId { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Purpose { get; init; } = string.Empty;
    public string Metric { get; init; } = string.Empty;
    public string Unit { get; init; } = string.Empty;
    public string DataNature { get; init; } = string.Empty;
    public List<ReportNarrativeDataPointDto> DataPoints { get; init; } = new();
    public List<string> KeyFindings { get; init; } = new();
    public string Population { get; init; } = string.Empty;
    public string Period { get; init; } = string.Empty;
    public string SourceId { get; init; } = string.Empty;
    public List<string> EvidenceIds { get; init; } = new();
    public string Status { get; init; } = "AVAILABLE";
    public List<string> Limitations { get; init; } = new();
    public List<string> AllowedClaims { get; init; } = new();
    public List<string> ForbiddenClaims { get; init; } = new();
}

public sealed class ReportNarrativeDataPointDto
{
    public string Label { get; init; } = string.Empty;
    public double Value { get; init; }
}

public sealed class ReportNarrativeTableDto
{
    public string TableId { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Purpose { get; init; } = string.Empty;
    public int RowCount { get; init; }
    public int DisplayedRows { get; init; }
    public List<string> ImportantColumns { get; init; } = new();
    public List<string> Filters { get; init; } = new();
    public List<string> KeyAggregates { get; init; } = new();
    public List<string> ImportantRows { get; init; } = new();
    public string DataNature { get; init; } = string.Empty;
    public string Status { get; init; } = "AVAILABLE";
    public string SourceId { get; init; } = string.Empty;
    public List<string> EvidenceIds { get; init; } = new();
    public List<string> Limitations { get; init; } = new();
}

public sealed class ReportNarrativeLimitationDto
{
    public string Code { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public string Source { get; init; } = string.Empty;
    public string Severity { get; init; } = "INFO";
    public string SourceId { get; init; } = string.Empty;
    public List<string> EvidenceIds { get; init; } = new();
    public string DataNature { get; init; } = "NOT_AVAILABLE";
    public string Status { get; init; } = "NOT_AVAILABLE";
}

public sealed class ReportNarrativeDto
{
    public List<ReportNarrativeBlockDto> Blocks { get; init; } = new();
    public ReportNarrativeItemDto ExecutiveSummary { get; init; } = new();
    public List<ReportNarrativeItemDto> SectionNarratives { get; init; } = new();
    public List<ReportNarrativeItemDto> KpiNarratives { get; init; } = new();
    public List<ReportNarrativeItemDto> ChartNarratives { get; init; } = new();
    public List<ReportNarrativeItemDto> TableNarratives { get; init; } = new();
    public List<ReportNarrativeItemDto> InsightNarratives { get; init; } = new();
    public List<ReportNarrativeItemDto> AlertNarratives { get; init; } = new();
    public List<ReportNarrativeItemDto> RecommendationNarratives { get; init; } = new();
    public List<ReportNarrativeItemDto> ActionPlanNarratives { get; init; } = new();
    public ReportNarrativeItemDto MethodologyNarrative { get; init; } = new();
    public List<ReportNarrativeItemDto> LimitationsNarrative { get; init; } = new();
    public string Language { get; init; } = "fr";
    public DateTime GeneratedAt { get; init; }
    public string GeneratorVersion { get; init; } = "deterministic-contract-v1";
    public string Status { get; init; } = "NOT_AVAILABLE";
}

public sealed class ReportNarrativeItemDto
{
    public string NarrativeId { get; init; } = string.Empty;
    public string SourceId { get; init; } = string.Empty;
    public string Text { get; init; } = string.Empty;
    public string DataNature { get; init; } = string.Empty;
    public List<string> EvidenceIds { get; init; } = new();
    public string Status { get; init; } = "NOT_AVAILABLE";
    public string Language { get; init; } = "fr";
    public string GeneratorVersion { get; init; } = "deterministic-contract-v1";
}

public sealed class ReportContributionDto
{
    public string Dimension { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public int Count { get; init; }
    public double Share { get; init; }
    public double Contribution { get; init; }
    public int Rank { get; init; }
}

public sealed class ReportTrendsDto
{
    /// <summary>
    /// Monthly periods containing at least one creation or closure event.
    /// Empty months are omitted.
    /// </summary>
    public List<ReportPeriodValueDto> Periods { get; init; } = new();
}

public sealed class ReportDataQualityDto
{
    public string Code { get; init; } = string.Empty;
    public string Metric { get; init; } = string.Empty;
    public int Count { get; init; }
    public string Severity { get; init; } = "Info";
    public string Message { get; init; } = string.Empty;
}

public sealed class ReportDataContext
{
    public required DateTime ReferenceTime { get; init; }
    public required DateTime? RequestedFrom { get; init; }
    public required DateTime? RequestedTo { get; init; }
    public required int TotalTickets { get; init; }
    public required int ActiveTickets { get; init; }
    public required int ClosedTickets { get; init; }
    /// <summary>Closed tickets with a non-null recorded satisfaction note.</summary>
    public required int TicketsWithNotes { get; init; }
    public int SatisfactionEligibleCount { get; init; }
    public int CohortClosureEligibleCount { get; init; }
    public int CohortClosedCount { get; init; }
    public required int ValidResolutionDurationCount { get; init; }
    public required int CappedDurations { get; init; }
    public required double? AverageResolutionMinutes { get; init; }
    public required double? AverageSatisfaction { get; init; }
    public double? MedianSatisfaction { get; init; }
    public int SlaCompliantCount { get; init; }
    public int SlaBreachedCount { get; init; }
    public int SlaMissingThresholdCount { get; init; }
    public int SlaInvalidThresholdCount { get; init; }
    public IReadOnlyList<ReportSatisfactionDistributionData> SatisfactionDistribution { get; init; } =
        Array.Empty<ReportSatisfactionDistributionData>();
    public required IReadOnlyList<double> ValidResolutionDurations { get; init; }
    public required IReadOnlyList<ReportWorkloadData> Workload { get; init; }
    public IReadOnlyList<ReportContributionData> CategoryContributions { get; init; } =
        Array.Empty<ReportContributionData>();
    public IReadOnlyList<ReportTrendData> Trends { get; init; } =
        Array.Empty<ReportTrendData>();
    public IReadOnlyList<ReportResolutionTrendData> ResolutionTrends { get; init; } =
        Array.Empty<ReportResolutionTrendData>();
    public IReadOnlyList<ReportHistoricalSlaTrendData> HistoricalSlaTrends { get; init; } =
        Array.Empty<ReportHistoricalSlaTrendData>();
    public DateTime? FirstCreation { get; init; }
    public DateTime? LastCreation { get; init; }
    public double? MedianResolutionMinutes
    {
        get
        {
            var sorted = ValidResolutionDurations.OrderBy(value => value).ToArray();
            if (sorted.Length == 0)
                return null;

            var middle = sorted.Length / 2;
            return sorted.Length % 2 == 0
                ? (sorted[middle - 1] + sorted[middle]) / 2d
                : sorted[middle];
        }

    }
    public double? P90ResolutionMinutes
    {
        get
        {
            var sorted = ValidResolutionDurations.OrderBy(value => value).ToArray();
            if (sorted.Length == 0)
                return null;

            var index = (sorted.Length - 1) * 0.90d;
            var lower = (int)Math.Floor(index);
            var upper = (int)Math.Ceiling(index);
            return sorted[lower] + (sorted[upper] - sorted[lower]) * (index - lower);
        }
    }
}

public sealed class ReportSatisfactionDistributionData
{
    public required int Note { get; init; }
    public required int Count { get; init; }
}

public sealed class ReportWorkloadData
{
    public int? AgentId { get; init; }
    public string Label { get; init; } = string.Empty;
    public int TotalTickets { get; init; }
    public int ActiveTickets { get; init; }
    public int ClosedTickets { get; init; }
}

public sealed class ReportContributionData
{
    public required int CategoryId { get; init; }
    public required int Count { get; init; }
}

public sealed class ReportTrendData
{
    public required int Year { get; init; }
    public required int Month { get; init; }
    public required int CreatedCount { get; init; }
    /// <summary>
    /// Number of tickets in the DateCreation-filtered population closed in this month.
    /// </summary>
    public required int ClosedCount { get; init; }
}

public sealed class ReportTicketData
{
    public int Id { get; init; }
    public DateTime DateCreation { get; init; }
    public DateTime? DateFermeture { get; init; }
    public TicketStatus Statut { get; init; }
    public TicketPriority Priorite { get; init; }
    public TicketCategory Categorie { get; init; }
    public int ClientId { get; init; }
    public int? AgentPrincipalId { get; init; }
    public double? DureeReelleMinutes { get; init; }
    public int? Note { get; init; }
}
