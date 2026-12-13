using SmartTickets.Core.DTOs.Report;

namespace SmartTickets.Infrastructure.Services;

public sealed class ReportActionPlanService
{
    public IReadOnlyList<ReportActionPlanItemDto> BuildFromFindings(
        IReadOnlyList<ReportFindingDto> findings,
        IReadOnlyList<ReportRecommendationDto>? recommendations = null)
    {
        ArgumentNullException.ThrowIfNull(findings);
        recommendations ??= Array.Empty<ReportRecommendationDto>();

        var recommendationsByFinding = recommendations
            .Where(recommendation => recommendation is not null)
            .Where(recommendation => !string.IsNullOrWhiteSpace(recommendation.FindingId))
            .GroupBy(recommendation => recommendation.FindingId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        return findings
            .Where(finding => finding is not null)
            .Where(finding => !string.IsNullOrWhiteSpace(finding.Id))
            .Where(finding => finding.Status is "AVAILABLE" or "PARTIAL" or "PUBLISHED")
            .Where(finding => finding.EvidenceIds.Count > 0)
            .Where(finding => finding.FindingType is
                "RESOLUTION_TAIL" or
                "HISTORICAL_SLA_DEGRADATION" or
                "CURRENT_SLA_RISK")
            .Select(finding => ToReviewStep(
                finding,
                recommendationsByFinding.TryGetValue(finding.Id, out var recommendation)
                    ? recommendation
                    : null))
            .Where(step => step is not null)
            .Select(step => step!)
            .ToList();
    }

    public IReadOnlyList<ReportActionPlanItemDto> BuildFromCanonicalRecommendations(
        IReadOnlyList<ReportRecommendationDto> recommendations)
    {
        ArgumentNullException.ThrowIfNull(recommendations);

        return recommendations
            .Where(recommendation => recommendation is not null)
            .Where(recommendation => recommendation.RecommendationClass == ReportRecommendationDto.HumanReviewClass)
            .Where(recommendation => !string.IsNullOrWhiteSpace(recommendation.FindingId))
            .Where(recommendation => !string.IsNullOrWhiteSpace(recommendation.Action))
            .Where(recommendation => !string.IsNullOrWhiteSpace(recommendation.Objective))
            .Where(recommendation => recommendation.EvidenceIds.Count > 0)
            .Where(recommendation => recommendation.Status == "AVAILABLE" || recommendation.Status == "PUBLISHED")
            .Select(ToReviewStep)
            .ToList();
    }

    public IReadOnlyList<ReportActionPlanItemDto> BuildFromCanonicalRecommendations(
        IReadOnlyList<ReportRecommendationDto> recommendations,
        IReadOnlyList<ReportFindingDto> findings)
    {
        ArgumentNullException.ThrowIfNull(recommendations);
        ArgumentNullException.ThrowIfNull(findings);

        var validFindings = findings
            .Where(finding => finding is not null)
            .Where(finding => !string.IsNullOrWhiteSpace(finding.Id))
            .Where(finding => finding.Status is "AVAILABLE" or "PUBLISHED")
            .Where(finding => finding.EvidenceIds.Count > 0)
            .ToDictionary(finding => finding.Id, StringComparer.OrdinalIgnoreCase);

        return BuildFromCanonicalRecommendations(recommendations)
            .Where(step => validFindings.TryGetValue(step.FindingId, out var finding) &&
                           step.EvidenceIds.All(evidenceId => finding.EvidenceIds.Contains(
                               evidenceId,
                               StringComparer.OrdinalIgnoreCase)))
            .ToList();
    }

    public IReadOnlyList<ReportActionPlanItemDto> Build(
        IReadOnlyList<ReportInsightDto> insights,
        IReadOnlyList<ReportRecommendationDto> recommendations)
    {
        ArgumentNullException.ThrowIfNull(insights);
        ArgumentNullException.ThrowIfNull(recommendations);

        return BuildFromCanonicalRecommendations(recommendations);
    }

    private static ReportActionPlanItemDto? ToReviewStep(
        ReportFindingDto finding,
        ReportRecommendationDto? recommendation)
    {
        var reviewAction = string.IsNullOrWhiteSpace(recommendation?.Action)
            ? BuildReviewAction(finding)
            : recommendation.Action;
        var objective = string.IsNullOrWhiteSpace(recommendation?.Objective)
            ? BuildObjective(finding)
            : recommendation.Objective;
        if (string.IsNullOrWhiteSpace(reviewAction) || string.IsNullOrWhiteSpace(objective))
            return null;

        var evidence = BuildSubject(finding);
        var metric = string.IsNullOrWhiteSpace(finding.MetricToMonitor)
            ? BuildMetric(finding)
            : finding.MetricToMonitor;

        return new ReportActionPlanItemDto
        {
            Id = recommendation is null
                ? $"ACTION_FINDING_{finding.Id}"
                : $"ACTION_{recommendation.Id}",
            FindingId = finding.Id,
            RecommendationId = recommendation?.Id ?? string.Empty,
            Origin = recommendation is null
                ? "CANONICAL_FINDING"
                : string.IsNullOrWhiteSpace(recommendation.Origin) ? "CANONICAL" : recommendation.Origin,
            Priority = recommendation?.Priority ?? string.Empty,
            Issue = evidence,
            Evidence = evidence,
            RecommendedAction = reviewAction,
            Objective = objective,
            MetricToMonitor = metric,
            SourceRecommendationIds = recommendation is null
                ? []
                : [recommendation.Id],
            SourceInsightIds = recommendation?.SourceInsightIds.ToList() ?? [],
            SourceAlertIds = recommendation?.SourceAlertIds.ToList() ?? [],
            EvidenceIds = finding.EvidenceIds
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.Ordinal)
                .ToList(),
            SourceId = $"report.action-plan.ACTION_FINDING_{finding.Id}",
            DataNature = finding.DataNature,
            SourceDataNature = finding.DataNature,
            Status = finding.Status,
            State = "HUMAN_REVIEW",
            StatusReason = "HUMAN_REVIEW_NON_OPERATIONAL",
            Owner = string.Empty,
            Horizon = string.Empty,
            ActionPlanState = "HUMAN_REVIEW"
        };
    }

    private static string BuildSubject(ReportFindingDto finding) =>
        finding.FindingType switch
        {
            "RESOLUTION_TAIL" => "Durées de résolution",
            "HISTORICAL_SLA_DEGRADATION" => "Conformité SLA historique",
            "CATEGORY_CONCENTRATION" when !string.IsNullOrWhiteSpace(finding.Category)
                => $"Catégorie {finding.Category}",
            "CURRENT_SLA_RISK" => "Risque SLA prédictif courant",
            "ACTIVITY_BACKLOG_GAP" => "Écart créations-clôtures",
            "REAL_SATISFACTION_ISSUE" => "Notes de satisfaction enregistrées",
            "PREDICTED_SATISFACTION_SIGNAL" => "Signal prédictif de satisfaction",
            "WORKLOAD_OVERLOAD_SIGNAL" => "Répartition de la charge observée",
            _ => string.IsNullOrWhiteSpace(finding.Title) ? "Constat analytique" : finding.Title
        };

    private static string BuildReviewAction(ReportFindingDto finding) =>
        finding.FindingType switch
        {
            "CURRENT_SLA_RISK" => "Examiner les tickets associés aux verdicts prédictifs SLA positifs.",
            "ACTIVITY_BACKLOG_GAP" => "Comparer les créations et clôtures des périodes disponibles.",
            "RESOLUTION_TAIL" => "Examiner les tickets clôturés dont la durée est nettement supérieure à la médiane.",
            "HISTORICAL_SLA_DEGRADATION" => "Examiner les tickets ayant dépassé leur SLA durant la période historique indiquée.",
            "CATEGORY_CONCENTRATION" => string.Empty,
            "WORKLOAD_OVERLOAD_SIGNAL" => "Comparer les volumes attribués aux agents ou groupes disponibles.",
            "REAL_SATISFACTION_ISSUE" => string.Empty,
            "PREDICTED_SATISFACTION_SIGNAL" => "Examiner les tickets associés aux scores prédictifs les plus défavorables.",
            _ => string.Empty
        };

    private static string BuildObjective(ReportFindingDto finding) =>
        finding.FindingType switch
        {
            "CURRENT_SLA_RISK" => "Vérifier dans ces tickets le niveau de risque, la priorité et les éléments déjà enregistrés, sans considérer la prédiction comme un dépassement historique.",
            "ACTIVITY_BACKLOG_GAP" => "Décrire les écarts de flux sans attribuer une cause.",
            "RESOLUTION_TAIL" => "Comparer les tickets les plus longs à la médiane observée, sans présumer une cause.",
            "HISTORICAL_SLA_DEGRADATION" => "Vérifier la période, le seuil applicable et les tickets concernés, sans inférer une cause.",
            "CATEGORY_CONCENTRATION" => "Décrire la contribution de la catégorie sans conclure à une surcharge.",
            "WORKLOAD_OVERLOAD_SIGNAL" => "Décrire la répartition observée sans conclure à une surcharge.",
            "REAL_SATISFACTION_ISSUE" => "Vérifier combien de tickets disposent d'une note défavorable et distinguer cette part du nombre total de notes enregistrées.",
            "PREDICTED_SATISFACTION_SIGNAL" => "Séparer les estimations du modèle des notes enregistrées.",
            _ => string.Empty
        };

    private static string BuildMetric(ReportFindingDto finding) =>
        finding.FindingType switch
        {
            "RESOLUTION_TAIL" => "Rapport 90e percentile / médiane",
            "HISTORICAL_SLA_DEGRADATION" => "Taux de conformité SLA historique",
            "CATEGORY_CONCENTRATION" => "Part de la catégorie la plus représentée",
            "CURRENT_SLA_RISK" => "Verdicts positifs parmi les prédictions SLA réussies",
            "ACTIVITY_BACKLOG_GAP" => "Écart créations-clôtures",
            "REAL_SATISFACTION_ISSUE" => "Part des notes enregistrées défavorables",
            "PREDICTED_SATISFACTION_SIGNAL" => "Part des prédictions de satisfaction défavorables",
            "WORKLOAD_OVERLOAD_SIGNAL" => "Répartition observée de la charge",
            _ => "Indicateur"
        };

    private static ReportActionPlanItemDto ToReviewStep(ReportRecommendationDto recommendation) =>
        new()
        {
            Id = $"ACTION_{recommendation.Id}",
            FindingId = recommendation.FindingId,
            RecommendationId = recommendation.Id,
            Origin = string.IsNullOrWhiteSpace(recommendation.Origin) ? "CANONICAL" : recommendation.Origin,
            Priority = string.Empty,
            Issue = recommendation.Evidence,
            Evidence = recommendation.Evidence,
            RecommendedAction = recommendation.Action,
            Objective = recommendation.Objective,
            MetricToMonitor = recommendation.MetricToMonitor,
            SourceRecommendationIds = [recommendation.Id],
            SourceInsightIds = recommendation.SourceInsightIds.ToList(),
            SourceAlertIds = recommendation.SourceAlertIds.ToList(),
            EvidenceIds = recommendation.EvidenceIds
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.Ordinal)
                .ToList(),
            SourceId = $"report.action-plan.ACTION_{recommendation.Id}",
            DataNature = recommendation.DataNature,
            SourceDataNature = recommendation.SourceDataNature,
            Status = recommendation.Status,
            State = "HUMAN_REVIEW",
            StatusReason = "HUMAN_REVIEW_NON_OPERATIONAL",
            Owner = string.Empty,
            Horizon = string.Empty,
            ActionPlanState = "HUMAN_REVIEW"
        };
}
