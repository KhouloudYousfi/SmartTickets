using SmartTickets.Core.Enums;

namespace SmartTickets.Core.DTOs.Analytics;

public sealed class AnalyticsDashboardRequest
{
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public string? Granularity { get; set; }
    public string? Timezone { get; set; }
    public TicketStatus[]? Status { get; set; }
    public TicketPriority[]? Priority { get; set; }
    public TicketCategory[]? Category { get; set; }
    public int? AgentId { get; set; }
    public string? DistributionDimension { get; set; }
    public int TopN { get; set; } = 5;
    public bool IncludeOthers { get; set; } = true;
}

public sealed class AnalyticsDashboardResponse
{
    public AnalyticsMetadata Metadata { get; init; } = new();
    public AnalyticsKpis Kpis { get; init; } = new();
    public List<FlowPeriod> Flow { get; init; } = new();
    public WorkloadSection Workload { get; init; } = new();
    public DistributionSection Distribution { get; init; } = new();
    public Dictionary<string, DistributionSection> Distributions { get; init; } = new();
    public AgingSection Aging { get; init; } = new();
    public ClientSection Clients { get; init; } = new();
    public List<ResolutionPeriod> Resolution { get; init; } = new();
    public CategoryPrioritySection CategoryPriority { get; init; } = new();
    public List<AnalyticsInsight> Insights { get; init; } = new();
    public List<AnalyticsRecommendation> Recommendations { get; init; } = new();
    public List<DataQualityWarning> DataQualityWarnings { get; init; } = new();
    public AnalyticsReportSummaryDto? Report { get; init; }
}

public sealed class AnalyticsReportSummaryDto
{
    public AnalyticsReportWorkloadDto Workload { get; init; } = new();
    public List<AnalyticsReportContributionDto> Contributions { get; init; } = new();
    public AnalyticsReportSlaDto Sla { get; init; } = new();
    public AnalyticsReportSatisfactionDto Satisfaction { get; init; } = new();
}

public sealed class AnalyticsReportWorkloadDto
{
    public List<AnalyticsReportAgentWorkloadDto> Agents { get; init; } = new();
}

public sealed class AnalyticsReportAgentWorkloadDto
{
    public int? AgentId { get; init; }
    public string Label { get; init; } = string.Empty;
    public int ActiveTickets { get; init; }
    public int ClosedTickets { get; init; }
}

public sealed class AnalyticsReportContributionDto
{
    public string Category { get; init; } = string.Empty;
    public int Count { get; init; }
    public double Contribution { get; init; }
}

public sealed class AnalyticsReportSlaDto
{
    public int CompliantCount { get; init; }
    public int BreachedCount { get; init; }
    public int TotalEligibleTickets { get; init; }
    public double? ComplianceRate { get; init; }
    public int MissingThresholdCount { get; init; }
    public int InvalidThresholdCount { get; init; }
}

public sealed class AnalyticsReportSatisfactionDto
{
    public AnalyticsReportRealSatisfactionDto Real { get; init; } = new();
}

public sealed class AnalyticsReportRealSatisfactionDto
{
    public int NoteCount { get; init; }
    public int Population { get; init; }
    public double? Coverage { get; init; }
    public double? Average { get; init; }
    public double? Median { get; init; }
    public List<AnalyticsReportSatisfactionDistributionDto> Distribution { get; init; } = new();
}

public sealed class AnalyticsReportSatisfactionDistributionDto
{
    public int Note { get; init; }
    public int Count { get; init; }
}

public sealed class AnalyticsMetadata
{
    public DateTime LastUpdated { get; init; }
    public DateTime ReferenceTime { get; init; }
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }
    public string Timezone { get; init; } = "UTC";
    public string DataScope { get; init; } = "CURRENT_OPERATIONAL_DATA";
    public Dictionary<string, string?> Filters { get; init; } = new();
}

public sealed class AnalyticsKpis
{
    public int Total { get; init; }
    public int Active { get; init; }
    public int FutureScheduled { get; init; }
    public int Closed { get; init; }
    public double? ClosureRate { get; init; }
    public int UnassignedActive { get; init; }
    public int CriticalActive { get; init; }
    public int AssignedActive { get; init; }
    public double? ResolutionMedianMinutes { get; init; }
    public double? AgingMedianDays { get; init; }
}

public sealed class FlowPeriod
{
    public string Period { get; init; } = string.Empty;
    public int CreatedCount { get; init; }
    public int ClosedCount { get; init; }
    public int NetFlow { get; init; }
    public double? ClosureRate { get; init; }
}

public sealed class WorkloadSection
{
    public List<AgentWorkload> Agents { get; init; } = new();
    public int UnassignedCount { get; init; }
    public double TopNShare { get; init; }
}

public sealed class AgentWorkload
{
    public int? AgentId { get; init; }
    public string Label { get; init; } = string.Empty;
    public int Count { get; init; }
    public double Share { get; init; }
}

public sealed class DistributionSection
{
    public string Dimension { get; init; } = "Status";
    public List<DistributionItem> Items { get; init; } = new();
}

public sealed class DistributionItem
{
    public string Label { get; init; } = string.Empty;
    public int Count { get; init; }
    public double Percentage { get; set; }
}

public sealed class AgingSection
{
    public int Count { get; init; }
    public double? MinDays { get; init; }
    public double? MedianDays { get; init; }
    public double? P75Days { get; init; }
    public double? P95Days { get; init; }
    public double? MaxDays { get; init; }
}

public sealed class ClientSection
{
    public List<ClientDemand> Items { get; init; } = new();
    public int OthersCount { get; init; }
    public int TotalEligible { get; init; }
    public int TopN { get; init; }
}

public sealed class ClientDemand
{
    public int ClientId { get; init; }
    public string Label { get; init; } = string.Empty;
    public int Count { get; init; }
    public double Share { get; init; }
}

public sealed class ResolutionPeriod
{
    public string Period { get; init; } = string.Empty;
    public double? MedianMinutes { get; init; }
    public double? MeanMinutes { get; init; }
    public int ClosedCount { get; init; }
}

public sealed class CategoryPrioritySection
{
    public List<string> Categories { get; init; } = new();
    public List<string> Priorities { get; init; } = new();
    public List<CategoryPriorityCell> Cells { get; init; } = new();
}

public sealed class CategoryPriorityCell
{
    public string Category { get; init; } = string.Empty;
    public string Priority { get; init; } = string.Empty;
    public int Count { get; init; }
    public double Share { get; init; }
}

public sealed class AnalyticsInsight
{
    public string InsightId { get; init; } = string.Empty;
    public string Metric { get; init; } = string.Empty;
    public int Numerator { get; init; }
    public int? Denominator { get; init; }
    public string Threshold { get; init; } = string.Empty;
    public string ThresholdStatus { get; init; } = string.Empty;
    public string Scope { get; init; } = string.Empty;
    public DateTime ReferenceTime { get; init; }
    public string Severity { get; init; } = string.Empty;
    public string Evidence { get; init; } = string.Empty;
}

public sealed class AnalyticsRecommendation
{
    public string RecommendationId { get; init; } = string.Empty;
    public string TriggeredByInsight { get; init; } = string.Empty;
    public string Condition { get; init; } = string.Empty;
    public string Recommendation { get; init; } = string.Empty;
    public string Priority { get; init; } = string.Empty;
    public string Scope { get; init; } = string.Empty;
    public string Evidence { get; init; } = string.Empty;
}

public sealed class DataQualityWarning
{
    public string Code { get; init; } = string.Empty;
    public string Metric { get; init; } = string.Empty;
    public int Count { get; init; }
    public string Scope { get; init; } = string.Empty;
}
