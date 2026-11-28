using SmartTickets.Core.DTOs.Report;
using SmartTickets.Core.Interfaces;

namespace SmartTickets.Infrastructure.Services;

public sealed class ReportNarrativeContextValidator : IReportNarrativeContextValidator
{
    private static readonly HashSet<string> DataNatures =
        new(StringComparer.Ordinal) { "OBSERVED", "PREDICTED", "DERIVED", "NORMATIVE", "NOT_AVAILABLE" };

    private static readonly HashSet<string> Statuses =
        new(StringComparer.Ordinal)
        {
            "AVAILABLE",
            "PARTIAL",
            "NOT_AVAILABLE",
            "NOT_AUTHORIZED",
            "INSUFFICIENT_DATA",
            "FAILED"
        };

    public IReadOnlyList<string> Validate(ReportNarrativeContextDto context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var errors = new List<string>();
        var requiredSections = new List<string>
        {
            "activity", "performance", "historical-sla", "sla-intelligence",
            "satisfaction", "workload", "topsis", "methodology"
        };
        if (context.Recommendations.Count > 0)
            requiredSections.Add("recommendations");
        if (context.ActionPlan.Count > 0)
            requiredSections.Add("action-plan");

        foreach (var section in requiredSections)
            if (!context.Sections.Any(item => item.SectionId == section))
                errors.Add($"Missing section: {section}");

        var evidence = context.Evidence.ToDictionary(item => item.EvidenceId, StringComparer.Ordinal);
        var sourceIds = new HashSet<string>(StringComparer.Ordinal)
        {
            context.ExecutiveSummary.SourceId
        };
        sourceIds.UnionWith(context.Sections.Select(item => item.SourceId));
        sourceIds.UnionWith(context.Kpis.Select(item => item.SourceId));
        sourceIds.UnionWith(context.Charts.Select(item => item.SourceId));
        sourceIds.UnionWith(context.Tables.Select(item => item.SourceId));
        sourceIds.UnionWith(context.Insights.Select(item => item.SourceId));
        sourceIds.UnionWith(context.Alerts.Select(item => item.SourceId));
        sourceIds.UnionWith(context.Recommendations.Select(item => item.SourceId));
        sourceIds.UnionWith(context.ActionPlan.Select(item => item.SourceId));
        sourceIds.UnionWith(context.Limitations.Select(item => item.SourceId));

        ValidateNatureAndStatus(context.ExecutiveSummary.DataNature, context.ExecutiveSummary.Status, "ExecutiveSummary", errors);
        ValidateReferences(context.ExecutiveSummary.SourceId, context.ExecutiveSummary.EvidenceIds, sourceIds, evidence, "ExecutiveSummary", errors);

        foreach (var item in context.Sections)
        {
            ValidateNatureAndStatus(item.DataNature, item.Status, item.SectionId, errors);
            ValidateReferences(item.SourceId, item.EvidenceIds, sourceIds, evidence, item.SectionId, errors);
        }

        foreach (var item in context.Kpis)
        {
            ValidateNatureAndStatus(item.DataNature, item.Status, item.KpiId, errors);
            ValidateReferences(item.SourceId, item.EvidenceIds, sourceIds, evidence, item.KpiId, errors);
        }

        foreach (var item in context.Charts)
        {
            ValidateNatureAndStatus(item.DataNature, item.Status, item.ChartId, errors);
            ValidateReferences(item.SourceId, item.EvidenceIds, sourceIds, evidence, item.ChartId, errors);
        }

        foreach (var item in context.Tables)
        {
            ValidateNatureAndStatus(item.DataNature, item.Status, item.TableId, errors);
            ValidateReferences(item.SourceId, item.EvidenceIds, sourceIds, evidence, item.TableId, errors);
        }

        foreach (var item in context.Insights)
        {
            ValidateNatureAndStatus(item.DataNature, item.Status, item.Id, errors);
            ValidateReferences(item.SourceId, item.EvidenceIds, sourceIds, evidence, item.Id, errors);
        }

        foreach (var item in context.Alerts)
        {
            ValidateNatureAndStatus(item.DataNature, item.Status, item.Id, errors);
            ValidateReferences(item.SourceId, item.EvidenceIds, sourceIds, evidence, item.Id, errors);
        }

        foreach (var item in context.Recommendations)
        {
            ValidateNatureAndStatus(item.DataNature, item.Status, item.Id, errors);
            ValidateReferences(item.SourceId, item.EvidenceIds, sourceIds, evidence, item.Id, errors);
            if (!context.Findings.Any(finding =>
                    string.Equals(finding.Id, item.FindingId, StringComparison.Ordinal)))
                errors.Add($"Orphan recommendation finding: {item.Id} -> {item.FindingId}");
            foreach (var source in item.SourceInsightIds)
                if (!context.Insights.Any(insight => insight.Id == source))
                    errors.Add($"Orphan recommendation insight: {item.Id} -> {source}");
            foreach (var source in item.SourceAlertIds)
                if (!context.Alerts.Any(alert => alert.Id == source))
                    errors.Add($"Orphan recommendation alert: {item.Id} -> {source}");
            foreach (var source in item.SourceKpiIds)
                if (!context.Kpis.Any(kpi => kpi.KpiId == source))
                    errors.Add($"Orphan recommendation KPI: {item.Id} -> {source}");
        }

        foreach (var item in context.ActionPlan)
        {
            ValidateNatureAndStatus(item.DataNature, item.Status, item.Id, errors);
            ValidateReferences(item.SourceId, item.EvidenceIds, sourceIds, evidence, item.Id, errors);
            if (!context.Findings.Any(finding =>
                    string.Equals(finding.Id, item.FindingId, StringComparison.Ordinal)))
                errors.Add($"Orphan action finding: {item.Id} -> {item.FindingId}");
            if (!string.IsNullOrWhiteSpace(item.RecommendationId) &&
                !context.Recommendations.Any(recommendation =>
                    string.Equals(recommendation.Id, item.RecommendationId, StringComparison.Ordinal) &&
                    string.Equals(recommendation.FindingId, item.FindingId, StringComparison.Ordinal)))
                errors.Add($"Orphan action recommendation: {item.Id} -> {item.RecommendationId}");
            foreach (var source in item.SourceRecommendationIds)
                if (!context.Recommendations.Any(recommendation => recommendation.Id == source))
                    errors.Add($"Orphan action source: {item.Id} -> {source}");
            foreach (var source in item.SourceInsightIds)
                if (!context.Insights.Any(insight => insight.Id == source))
                    errors.Add($"Orphan action insight: {item.Id} -> {source}");
            foreach (var source in item.SourceAlertIds)
                if (!context.Alerts.Any(alert => alert.Id == source))
                    errors.Add($"Orphan action alert: {item.Id} -> {source}");
        }

        foreach (var item in context.Limitations)
        {
            ValidateNatureAndStatus(item.DataNature, item.Status, item.Code, errors);
            ValidateReferences(item.SourceId, item.EvidenceIds, sourceIds, evidence, item.Code, errors);
        }

        foreach (var item in context.Evidence)
        {
            ValidateNatureAndStatus(item.DataNature, item.Status, item.EvidenceId, errors);
            if (!sourceIds.Contains(item.SourceId))
                errors.Add($"Orphan evidence source: {item.EvidenceId} -> {item.SourceId}");
        }

        return errors;
    }

    private static void ValidateReferences(
        string sourceId,
        IEnumerable<string> evidenceIds,
        ISet<string> sourceIds,
        IReadOnlyDictionary<string, ReportNarrativeEvidenceDto> evidence,
        string owner,
        ICollection<string> errors)
    {
        if (string.IsNullOrWhiteSpace(sourceId) || !sourceIds.Contains(sourceId))
            errors.Add($"Missing source: {owner}");

        foreach (var evidenceId in evidenceIds)
            if (!evidence.ContainsKey(evidenceId))
                errors.Add($"Orphan evidence reference: {owner} -> {evidenceId}");
    }

    private static void ValidateNatureAndStatus(
        string dataNature,
        string status,
        string owner,
        ICollection<string> errors)
    {
        if (!DataNatures.Contains(dataNature))
            errors.Add($"Invalid data nature: {owner} -> {dataNature}");
        if (!Statuses.Contains(status))
            errors.Add($"Invalid status: {owner} -> {status}");
    }
}
