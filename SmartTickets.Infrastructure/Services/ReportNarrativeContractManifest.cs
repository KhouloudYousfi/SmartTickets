using SmartTickets.Core.DTOs.Report;

namespace SmartTickets.Infrastructure.Services;

public sealed class ReportNarrativeContractManifest
{
    private static readonly string[] BaseSectionIds =
    {
        "executive-summary", "activity", "performance", "historical-sla", "sla-intelligence",
        "satisfaction", "satisfaction-real", "satisfaction-predicted", "workload", "topsis",
        "insights", "alerts", "methodology", "limitations"
    };

    public IReadOnlyList<string> SectionIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> KpiIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> ChartIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> TableIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> InsightIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> AlertIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> RecommendationIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> ActionPlanIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> NotPresentInCurrentReportContract { get; init; } = new[]
    {
        "performance-resolution",
        "historical-sla-compliance",
        "sla-risk-by-category",
        "sla-risk-by-agent",
        "sla-risk-evolution",
        "sla-risk-probability-buckets",
        "sla-risk-priority-heatmap",
        "real-satisfaction",
        "predicted-satisfaction",
        "topsis-prioritisation"
    };
    public bool HasExecutiveSummary { get; init; } = true;
    public bool HasMethodology { get; init; } = true;
    public bool HasLimitations { get; init; } = true;

    public static ReportNarrativeContractManifest FromReport(ReportResponseDto report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var sections = BaseSectionIds.ToList();
        if (report.Recommendations.Count > 0)
            sections.Add("recommendations");
        if (report.ActionPlan.Count > 0)
            sections.Add("action-plan");

        var charts = new List<string>();
        if (report.Trends.Periods.Count > 0)
            charts.Add("activity-trends");
        if (report.Contributions.Count > 0 || report.Kpis.TotalTickets > 0)
            charts.Add("category-distribution");
        if (report.PredictiveSla.RiskDistribution.Count > 0 ||
            report.PredictiveSla.PopulationTotal > 0 ||
            report.PredictiveSla.PopulationEligible > 0 ||
            report.PredictiveSla.PredictionsFailed > 0)
            charts.Add("sla-risk-distribution");
        if (report.Performance.ResolutionTrends.Count > 0)
            charts.Add("resolution-trends");
        if (report.Sla.HistoricalTrends.Count > 0)
            charts.Add("historical-sla-trends");
        if (report.PredictiveSla.ProbabilityBuckets.Count > 0 ||
            report.PredictiveSla.PopulationTotal > 0 ||
            report.PredictiveSla.PopulationEligible > 0 ||
            report.PredictiveSla.PredictionsFailed > 0)
            charts.Add("sla-risk-probability-buckets");
        if (report.PredictiveSla.PriorityHeatmap.Count > 0)
            charts.Add("sla-risk-priority-heatmap");
        if (report.Satisfaction.Real.Distribution.Count > 0 ||
            report.Satisfaction.Real.Population > 0)
            charts.Add("satisfaction-real-distribution");
        if (report.PredictiveSatisfaction.Distribution.Count > 0 ||
            report.PredictiveSatisfaction.PopulationEligible > 0 ||
            report.PredictiveSatisfaction.PredictionsFailed > 0)
            charts.Add("satisfaction-current-distribution");
        if (report.PredictiveSla.ByCategory.Count > 0)
            charts.Add("sla-risk-by-category");
        if (report.PredictiveSla.ByAgent.Count > 0)
            charts.Add("sla-risk-by-agent");
        if (report.Workload.Agents.Count > 0)
            charts.Add("workload-by-agent");

        return new ReportNarrativeContractManifest
        {
            SectionIds = sections,
            KpiIds = report.Kpis.Items.Select(item => item.Key)
                .Concat(new[]
                {
                    "predictive-sla-risk-rate",
                    "predictive-sla-eligible",
                    "predictive-sla-succeeded",
                    "predictive-sla-high-critical",
                    "predictive-sla-critical-risk",
                    "predictive-sla-critical",
                    "predictive-sla-high",
                    "predictive-sla-coverage",
                    "predictive-sla-failures",
                    "real-satisfaction-average",
                    "real-satisfaction-population",
                    "valid-resolution-count",
                    "historical-sla-compliance-rate", "historical-sla-eligible",
                    "historical-sla-compliant", "historical-sla-breached",
                    "predicted-satisfaction-average"
                })
                .Distinct(StringComparer.Ordinal)
                .ToList(),
            ChartIds = charts,
            TableIds = new[]
            {
                "topsis-ranking", "agent-workload",
                "sla-risk-tickets", "sla-risk-category", "sla-risk-agent"
            }.Where(id => id switch
            {
                "sla-risk-tickets" => report.PredictiveSla.RiskTickets.Count > 0,
                "sla-risk-category" => report.PredictiveSla.ByCategory.Count > 0,
                "sla-risk-agent" => report.PredictiveSla.ByAgent.Count > 0,
                _ => true
            }).ToList(),
            InsightIds = report.Insights.Select(item => item.Id).ToList(),
            AlertIds = report.Alerts.Select(item => item.Id).ToList(),
            RecommendationIds = report.Recommendations.Select(item => item.Id).ToList(),
            ActionPlanIds = report.ActionPlan.Select(item => item.Id).ToList()
        };
    }
}
