using SmartTickets.Core.DTOs.Report;
using SmartTickets.Core.Interfaces;

namespace SmartTickets.Infrastructure.Services;

public sealed class ReportNarrativeCoverageValidator : IReportNarrativeCoverageValidator
{
    public IReadOnlyList<string> Validate(
        ReportResponseDto report,
        ReportNarrativeContextDto context)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(context);

        var errors = new List<string>();
        var manifest = ReportNarrativeContractManifest.FromReport(report);
        Require(
            context.ExecutiveSummary,
            context.ExecutiveSummary.SourceId,
            context.ExecutiveSummary.EvidenceIds,
            "executive-summary",
            errors);

        var sectionIds = context.Sections.Select(item => item.SectionId).ToHashSet(StringComparer.Ordinal);
        foreach (var sectionId in manifest.SectionIds)
            if (!sectionIds.Contains(sectionId))
                errors.Add($"Missing section: {sectionId}");

        ValidateItems(
            manifest.KpiIds.ToHashSet(StringComparer.Ordinal),
            context.Kpis.Select(item => item.KpiId),
            context.Kpis.Select(item => (item.KpiId, item.SourceId, item.EvidenceIds)),
            "KPI",
            errors);

        ValidateItems(
            manifest.InsightIds.ToHashSet(StringComparer.Ordinal),
            context.Insights.Select(item => item.Id),
            context.Insights.Select(item => (item.Id, item.SourceId, item.EvidenceIds)),
            "insight",
            errors);

        ValidateItems(
            manifest.AlertIds.ToHashSet(StringComparer.Ordinal),
            context.Alerts.Select(item => item.Id),
            context.Alerts.Select(item => (item.Id, item.SourceId, item.EvidenceIds)),
            "alert",
            errors);

        ValidateItems(
            manifest.RecommendationIds.ToHashSet(StringComparer.Ordinal),
            context.Recommendations.Select(item => item.Id),
            context.Recommendations.Select(item => (item.Id, item.SourceId, item.EvidenceIds)),
            "recommendation",
            errors);

        ValidateItems(
            manifest.ActionPlanIds.ToHashSet(StringComparer.Ordinal),
            context.ActionPlan.Select(item => item.Id),
            context.ActionPlan.Select(item => (item.Id, item.SourceId, item.EvidenceIds)),
            "action",
            errors);

        ValidateItems(
            manifest.ChartIds.ToHashSet(StringComparer.Ordinal),
            context.Charts.Select(item => item.ChartId),
            context.Charts.Select(item => (item.ChartId, item.SourceId, item.EvidenceIds)),
            "chart",
            errors);

        ValidateItems(
            manifest.TableIds.ToHashSet(StringComparer.Ordinal),
            context.Tables.Select(item => item.TableId),
            context.Tables.Select(item => (item.TableId, item.SourceId, item.EvidenceIds)),
            "table",
            errors);

        if (manifest.HasMethodology && !context.Sections.Any(item => item.SectionId == "methodology"))
            errors.Add("Missing methodology narrative");
        if (manifest.HasLimitations && context.Limitations.Count == 0)
            errors.Add("Missing limitation narrative");

        return errors;
    }

    private static void ValidateItems(
        IReadOnlySet<string> reportIds,
        IEnumerable<string> narrativeIds,
        IEnumerable<(string Id, string SourceId, List<string> EvidenceIds)> narrativeItems,
        string kind,
        ICollection<string> errors)
    {
        var actualIds = narrativeIds.ToHashSet(StringComparer.Ordinal);
        foreach (var id in reportIds)
            if (!actualIds.Contains(id))
                errors.Add($"Missing {kind}: {id}");
        foreach (var item in narrativeItems)
            Require(item.Id, item.SourceId, item.EvidenceIds, kind, errors);
    }

    private static void Require(
        object? item,
        string sourceId,
        IEnumerable<string> evidenceIds,
        string kind,
        ICollection<string> errors)
    {
        if (item is null)
            errors.Add($"Missing {kind}");
        if (string.IsNullOrWhiteSpace(sourceId))
            errors.Add($"Missing source: {kind}");
        if (!evidenceIds.Any())
            errors.Add($"Missing evidence: {kind}");
    }
}
