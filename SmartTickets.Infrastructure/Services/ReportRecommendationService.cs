using System.Globalization;
using SmartTickets.Core.DTOs.Report;
using SmartTickets.Core.Narrative;

namespace SmartTickets.Infrastructure.Services;

public sealed class ReportRecommendationService
{
    private static readonly string[] RequiredRecommendationPolicies =
        ["BD-01", "BD-02"];

    private readonly INarrativePolicyRegistry _policies;
    private readonly INarrativeTemplateCatalog _templates;
    private readonly INarrativeClauseComposer _composer;

    public ReportRecommendationService(
        INarrativePolicyRegistry? policies = null,
        INarrativeTemplateCatalog? templates = null,
        INarrativeClauseComposer? composer = null)
    {
        _policies = policies ?? new ProjectPolicyRegistry();
        _templates = templates ?? new NarrativeTemplateCatalog();
        _composer = composer ?? new NarrativeClauseComposer();
    }

    public IReadOnlyList<ReportRecommendationDto> GenerateFromFindings(
        IReadOnlyList<ReportFindingDto> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);
        return GenerateFromFindings(findings, Array.Empty<ReportInsightDto>());
    }

    public IReadOnlyList<ReportRecommendationDto> GenerateFromFindings(
        IReadOnlyList<ReportFindingDto> findings,
        IReadOnlyList<ReportInsightDto> insights)
    {
        ArgumentNullException.ThrowIfNull(findings);
        ArgumentNullException.ThrowIfNull(insights);
        return GenerateFromFindings(findings, insights, Array.Empty<ReportAlertDto>());
    }

    public IReadOnlyList<ReportRecommendationDto> GenerateFromFindings(
        IReadOnlyList<ReportFindingDto> findings,
        IReadOnlyList<ReportInsightDto> insights,
        IReadOnlyList<ReportAlertDto> alerts)
        => GenerateWithPolicyOutcomes(findings, insights, alerts).Recommendations;

    public ReportRecommendationGenerationResult GenerateWithPolicyOutcomes(
        IReadOnlyList<ReportFindingDto> findings,
        IReadOnlyList<ReportInsightDto> insights,
        IReadOnlyList<ReportAlertDto> alerts,
        ReportMetadataDto? metadata = null)
    {
        ArgumentNullException.ThrowIfNull(findings);
        ArgumentNullException.ThrowIfNull(insights);
        ArgumentNullException.ThrowIfNull(alerts);

        var matchingInsights = insights
            .Where(IsEligibleInsight)
            .ToList();
        var sourceAlerts = alerts
            .Where(alert => alert is not null)
            .Where(alert => !string.IsNullOrWhiteSpace(alert.Id))
            .ToList();

        var recommendations = new List<ReportRecommendationDto>();
        var blockedRecommendations = new List<ReportPolicyBlockedRecommendationDto>();
        foreach (var finding in findings.Where(IsEligibleFinding))
        {
            var linkedInsights = matchingInsights
                .Where(insight => MatchesFinding(insight, finding))
                .ToList();
            var linkedInsightId = linkedInsights.Count == 1
                ? linkedInsights[0].Id
                : string.Empty;
            var linkedAlertIds = linkedInsights
                .SelectMany(insight => sourceAlerts
                    .Where(alert => MatchesAlert(finding, insight, alert))
                    .Select(alert => alert.Id))
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            foreach (var state in ResolveRecommendationStates(finding))
            {
                var action = BuildAction(state, finding);
                var objective = BuildObjective(state, finding);
                var recommendationClass = ResolveRecommendationClass(finding, state);
                if (string.IsNullOrWhiteSpace(action) ||
                    string.IsNullOrWhiteSpace(recommendationClass) ||
                    string.IsNullOrWhiteSpace(objective))
                {
                    continue;
                }

                var recommendationId = $"RECOMMENDATION_{finding.Id}_{state}";
                var unresolvedPolicyIds = recommendationClass == ReportRecommendationDto.OperationalClass
                    ? GetUnresolvedRequiredPolicies(finding)
                    : Array.Empty<string>();

                if (unresolvedPolicyIds.Count > 0)
                {
                    blockedRecommendations.Add(new ReportPolicyBlockedRecommendationDto
                    {
                        Id = recommendationId,
                        FindingId = finding.Id,
                        FindingType = finding.FindingType,
                        RecommendationState = state,
                        ActionPlanState = ResolveActionPlanState(state, finding),
                        StatusReason = $"POLICY_UNRESOLVED:{string.Join(",", unresolvedPolicyIds)}",
                        UnresolvedPolicyIds = unresolvedPolicyIds.ToList(),
                        EvidenceIds = finding.EvidenceIds
                            .Where(id => !string.IsNullOrWhiteSpace(id))
                            .Distinct(StringComparer.Ordinal)
                            .ToList(),
                        SourceInsightIds = linkedInsights.Select(insight => insight.Id).ToList(),
                        SourceAlertIds = linkedAlertIds,
                        SourceId = $"report.recommendation.{recommendationId}"
                    });
                    continue;
                }

                recommendations.Add(new ReportRecommendationDto
                {
                    Id = recommendationId,
                    FindingId = finding.Id,
                    InsightId = linkedInsightId,
                    Origin = linkedInsights.Count > 0 ? "CANONICAL_LINKED" : "CANONICAL",
                    Priority = ResolvePriority(state, finding),
                    Evidence = BuildEvidence(finding, metadata),
                    Action = action,
                    Objective = objective,
                    MetricToMonitor = BuildMetricToMonitor(finding),
                    SourceInsightIds = linkedInsights.Select(insight => insight.Id).ToList(),
                    SourceAlertIds = linkedAlertIds,
                    EvidenceIds = finding.EvidenceIds
                        .Where(id => !string.IsNullOrWhiteSpace(id))
                        .Distinct(StringComparer.Ordinal)
                        .ToList(),
                    SourceId = $"report.recommendation.RECOMMENDATION_{finding.Id}_{state}",
                    DataNature = recommendationClass == ReportRecommendationDto.HumanReviewClass
                        ? finding.DataNature
                        : "NORMATIVE",
                    SourceDataNature = string.IsNullOrWhiteSpace(finding.DataNature) ? "DERIVED" : finding.DataNature,
                    Status = "AVAILABLE",
                    State = state,
                    StatusReason = recommendationClass == ReportRecommendationDto.HumanReviewClass
                        ? "HUMAN_REVIEW_NON_OPERATIONAL"
                        : "AUTHORIZED_BY_OPERATIONAL_POLICIES",
                    RecommendationClass = recommendationClass,
                    Owner = string.Empty,
                    Horizon = string.Empty,
                    FindingType = finding.FindingType,
                    RecommendationState = state,
                    ActionPlanState = recommendationClass == ReportRecommendationDto.HumanReviewClass
                        ? "HUMAN_REVIEW"
                        : ResolveActionPlanState(state, finding)
                });
            }
        }

        return new ReportRecommendationGenerationResult(recommendations, blockedRecommendations);
    }

    public IReadOnlyList<ReportRecommendationDto> Generate(
        IReadOnlyList<ReportInsightDto> insights)
    {
        ArgumentNullException.ThrowIfNull(insights);
        return Array.Empty<ReportRecommendationDto>();
    }

    private bool IsEligibleFinding(ReportFindingDto finding)
    {
        if (finding is null)
            return false;

        if (string.IsNullOrWhiteSpace(finding.Id) || string.IsNullOrWhiteSpace(finding.Statement))
            return false;

        var statusIsEligible = string.Equals(finding.Status, "PUBLISHED", StringComparison.OrdinalIgnoreCase)
            || string.Equals(finding.Status, "AVAILABLE", StringComparison.OrdinalIgnoreCase);
        if (!statusIsEligible)
            return false;

        var policyBlocked = finding.StatusReason.Contains("POLICY_UNRESOLVED", StringComparison.OrdinalIgnoreCase)
            || finding.StatusReason.Contains("NOT_AUTHORIZED", StringComparison.OrdinalIgnoreCase)
            || finding.StatusReason.Contains("INVALID_SEMANTIC_STATE", StringComparison.OrdinalIgnoreCase);
        if (policyBlocked)
            return false;

        if (finding.EvidenceIds.Count == 0 ||
            string.Equals(finding.State, "INSUFFICIENT_DATA", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(finding.FindingState, "INSUFFICIENT_DATA", StringComparison.OrdinalIgnoreCase) ||
            !IsSupportedFindingType(finding.FindingType))
            return false;

        if (finding.SemanticCategory is not ("MATERIAL_ANALYTICAL_FINDING" or "PREDICTIVE_SIGNAL"))
            return false;

        return true;
    }

    private IReadOnlyList<string> GetUnresolvedRequiredPolicies(ReportFindingDto finding)
    {
        var requiredPolicies = RequiredRecommendationPolicies
            .Concat(ReportFindingGateService.RequiredPoliciesFor(finding.FindingType))
            .Concat(finding.RequiredPolicies)
            .Where(policyId => !string.IsNullOrWhiteSpace(policyId))
            .Distinct(StringComparer.Ordinal);

        return requiredPolicies
            .Where(policyId =>
            {
                try
                {
                    return !_policies.IsPolicyResolved(policyId);
                }
                catch (KeyNotFoundException)
                {
                    return true;
                }
            })
            .ToList();
    }

    private static string? ResolveRecommendationClass(ReportFindingDto finding, string state) =>
        (finding.FindingType, state) switch
        {
            ("CURRENT_SLA_RISK", "MATERIAL_EXPOSURE" or "HIGH_EXPOSURE" or "CRITICAL_DOMINANT") =>
                ReportRecommendationDto.HumanReviewClass,
            ("ACTIVITY_BACKLOG_GAP", "MATERIAL_BACKLOG" or "SEVERE_BACKLOG") =>
                ReportRecommendationDto.HumanReviewClass,
            ("HISTORICAL_SLA_DEGRADATION", "DEGRADED_COMPLIANCE" or "SEVERELY_DEGRADED_COMPLIANCE") =>
                ReportRecommendationDto.HumanReviewClass,
            ("CATEGORY_CONCENTRATION", "MATERIAL_CONCENTRATION") =>
                null,
            ("WORKLOAD_OVERLOAD_SIGNAL", "MATERIAL_CONCENTRATION" or "SEVERE_CONCENTRATION") =>
                ReportRecommendationDto.HumanReviewClass,
            ("REAL_SATISFACTION_ISSUE", "MATERIAL_UNFAVORABLE" or "SEVERE_UNFAVORABLE") =>
                null,
            ("PREDICTED_SATISFACTION_SIGNAL", "MATERIAL_UNFAVORABLE" or "SEVERE_UNFAVORABLE") =>
                null,
            ("RESOLUTION_TAIL", "MATERIAL_TAIL" or "SEVERE_TAIL") =>
                ReportRecommendationDto.HumanReviewClass,
            ("CATEGORY_CONCENTRATION", "SEVERE_CONCENTRATION") =>
                null,
            _ => null
        };

    private static bool IsSupportedFindingType(string? findingType) =>
        findingType is "CURRENT_SLA_RISK"
            or "ACTIVITY_BACKLOG_GAP"
            or "RESOLUTION_TAIL"
            or "HISTORICAL_SLA_DEGRADATION"
            or "CATEGORY_CONCENTRATION"
            or "REAL_SATISFACTION_ISSUE"
            or "PREDICTED_SATISFACTION_SIGNAL"
            or "WORKLOAD_OVERLOAD_SIGNAL";

    private static bool IsEligibleInsight(ReportInsightDto insight)
    {
        if (insight is null)
            return false;

        if (string.IsNullOrWhiteSpace(insight.Id) || string.IsNullOrWhiteSpace(insight.Statement))
            return false;

        return string.Equals(insight.Status, "AVAILABLE", StringComparison.OrdinalIgnoreCase)
            || string.Equals(insight.Status, "PARTIAL", StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchesFinding(ReportInsightDto insight, ReportFindingDto finding)
    {
        if (!string.IsNullOrWhiteSpace(finding.SourceFactId) &&
            string.Equals(insight.Id, finding.SourceFactId, StringComparison.OrdinalIgnoreCase))
            return true;

        if (string.Equals(insight.Id, finding.Id, StringComparison.OrdinalIgnoreCase))
            return true;

        if (!string.IsNullOrWhiteSpace(finding.Statement) &&
            !string.IsNullOrWhiteSpace(insight.Statement) &&
            string.Equals(finding.Statement.Trim(), insight.Statement.Trim(), StringComparison.OrdinalIgnoreCase))
            return true;

        var findingEvidence = finding.EvidenceIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var insightEvidence = insight.EvidenceIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return findingEvidence.Count > 0 && insightEvidence.Count > 0 && findingEvidence.Overlaps(insightEvidence);
    }

    private static bool MatchesAlert(
        ReportFindingDto finding,
        ReportInsightDto insight,
        ReportAlertDto alert)
    {
        if (finding.FindingType == "CURRENT_SLA_RISK" &&
            insight.FindingType == "CURRENT_SLA_RISK" &&
            insight.Id == "PREDICTIVE_SLA_RISK_PRESENT")
            return alert.Id == "ALERT_PREDICTIVE_SLA_RISK";

        return false;
    }

    private static string BuildEvidence(
        ReportFindingDto finding,
        ReportMetadataDto? metadata)
    {
        var facts = new List<string>();
        switch (finding.FindingType)
        {
            case "RESOLUTION_TAIL":
                AddDurationEvidence(facts, "Durée moyenne", finding.AverageMinutes);
                AddDurationEvidence(facts, "Durée médiane", finding.MedianMinutes);
                AddDurationEvidence(facts, "25e percentile", finding.P25Minutes);
                AddDurationEvidence(facts, "75e percentile", finding.P75Minutes);
                AddDurationEvidence(facts, "90e percentile", finding.P90Minutes);
                AddCountEvidence(facts, finding.PopulationCount, "durées valides");
                break;
            case "HISTORICAL_SLA_DEGRADATION":
                AddCountEvidence(facts, finding.CompliantCount, "tickets conformes");
                AddCountEvidence(facts, finding.Numerator, "dépassements observés");
                AddCountEvidence(facts, finding.PopulationCount, "tickets éligibles");
                if (finding.PopulationCount > 0 &&
                    finding.CompliantCount >= 0 &&
                    finding.Numerator >= 0 &&
                    finding.CompliantCount + (long)finding.Numerator == finding.PopulationCount)
                {
                    facts.Add($"Taux de conformité : {FormatPercent((double)finding.CompliantCount / finding.PopulationCount * 100d)}");
                    facts.Add($"Taux de dépassement : {FormatPercent((double)finding.Numerator / finding.PopulationCount * 100d)}");
                }
                break;
            case "CATEGORY_CONCENTRATION":
                if (!string.IsNullOrWhiteSpace(finding.Category))
                    facts.Add($"Catégorie la plus représentée : {finding.Category}");
                AddCountEvidence(facts, finding.Numerator, "tickets");
                AddCountEvidence(facts, finding.PopulationCount, "tickets analysés");
                if (finding.Rate is double share && double.IsFinite(share) && share is >= 0 and <= 100)
                    facts.Add($"Part observée : {FormatPercent(share)}");
                break;
            case "REAL_SATISFACTION_ISSUE":
                AddCountEvidence(facts, finding.Numerator, "notes défavorables");
                AddCountEvidence(facts, finding.NoteCount > 0 ? finding.NoteCount : finding.PopulationCount, "notes enregistrées");
                if (finding.Rate is double satisfactionRate && double.IsFinite(satisfactionRate) && satisfactionRate is >= 0 and <= 100)
                    facts.Add($"Part des notes enregistrées défavorables : {FormatPercent(satisfactionRate)}");
                break;
            case "CURRENT_SLA_RISK":
                if (finding.PredictiveAsOf is DateTime asOf)
                    facts.Add($"Évaluation prédictive au {FormatPredictiveAsOf(asOf)}");
                facts.Add($"{FormatNumber(finding.Numerator)} verdicts positifs parmi {FormatNumber(finding.PopulationCount)} prédictions SLA réussies");
                if (finding.Rate is double riskRate && double.IsFinite(riskRate) && riskRate is >= 0 and <= 100)
                    facts.Add($"Part observée : {FormatPercent(riskRate)}");
                if (finding.SecondaryCount > 0)
                    facts.Add($"{FormatNumber(finding.SecondaryCount)} prédictions classées Critique");
                break;
            default:
                if (!string.IsNullOrWhiteSpace(finding.Statement))
                    facts.Add(finding.Statement.Trim());
                break;
        }

        var period = finding.FindingType is "CURRENT_SLA_RISK" or "PREDICTED_SATISFACTION_SIGNAL"
            ? string.Empty
            : FormatPeriod(metadata);
        return string.Join(" ", new[] { period, string.Join("; ", facts) }
            .Where(value => !string.IsNullOrWhiteSpace(value)));
    }

    private string BuildAction(string state, ReportFindingDto finding)
    {
        var reviewFocus = BuildReviewFocus(finding, state);
        if (string.IsNullOrWhiteSpace(reviewFocus))
            return string.Empty;

        return _composer.Compose(
            _templates.Get("RECOMMENDATION"),
            new Dictionary<string, string>(StringComparer.Ordinal) { ["text"] = reviewFocus },
            finding.FindingType);
    }

    private static string BuildReviewFocus(ReportFindingDto finding, string state)
    {
        return finding.FindingType switch
        {
            "CURRENT_SLA_RISK" when state == "CRITICAL_DOMINANT" =>
                "examiner les tickets associés aux prédictions classées Critique",
            "CURRENT_SLA_RISK" =>
                "examiner les tickets associés aux verdicts prédictifs SLA positifs",
            "ACTIVITY_BACKLOG_GAP" =>
                "comparer les volumes de créations et de clôtures des périodes disponibles",
            "RESOLUTION_TAIL" =>
                "examiner les tickets associés aux durées de résolution les plus élevées",
            "HISTORICAL_SLA_DEGRADATION" =>
                "examiner les tickets ayant dépassé leur seuil SLA durant la période historique analysée",
            "CATEGORY_CONCENTRATION" =>
                "comparer la catégorie la plus représentée aux autres catégories observées",
            "WORKLOAD_OVERLOAD_SIGNAL" =>
                "comparer les volumes attribués entre les agents concernés",
            "REAL_SATISFACTION_ISSUE" =>
                "examiner les notes effectivement enregistrées dans la population concernée",
            "PREDICTED_SATISFACTION_SIGNAL" =>
                "vérifier les tickets associés au signal prédictif de satisfaction",
            _ => string.Empty
        };
    }

    private static string BuildObjective(string state, ReportFindingDto finding)
    {
        _ = state;
        return finding.FindingType switch
        {
            "CURRENT_SLA_RISK" => "Comparer les verdicts prédictifs aux éléments disponibles dans les tickets concernés.",
            "ACTIVITY_BACKLOG_GAP" => "Décrire les écarts de flux sans en attribuer la cause.",
            "RESOLUTION_TAIL" => "Comparer les durées concernées à la médiane observée.",
            "HISTORICAL_SLA_DEGRADATION" => "Décrire les parts de conformité et de dépassement dans la cohorte historique.",
            "CATEGORY_CONCENTRATION" => "Décrire la part de la catégorie la plus représentée dans la population analysée.",
            "WORKLOAD_OVERLOAD_SIGNAL" => "Décrire la répartition observée sans conclure à une surcharge.",
            "REAL_SATISFACTION_ISSUE" => "Vérifier combien de tickets disposent d'une note défavorable et distinguer cette part du nombre total de notes enregistrées.",
            "PREDICTED_SATISFACTION_SIGNAL" => "Séparer les estimations du modèle des notes enregistrées.",
            _ => string.Empty
        };
    }

    private static string BuildMetricToMonitor(ReportFindingDto finding) =>
        finding.MetricToMonitor ?? string.Empty;

    private static string FormatPeriod(ReportMetadataDto? metadata)
    {
        if (metadata is null)
            return "Période historique analysée non renseignée.";

        var timeZone = string.IsNullOrWhiteSpace(metadata.TimeZone) ? "UTC" : metadata.TimeZone;
        var culture = CultureInfo.GetCultureInfo("fr-FR");
        if (!metadata.From.HasValue && !metadata.To.HasValue)
            return "Période historique analysée : tout l’historique disponible.";
        if (!metadata.From.HasValue)
        {
            var to = ReportPeriodHelper.ConvertToLocalTime(metadata.To!.Value.AddTicks(-1), timeZone);
            return $"Période historique analysée : jusqu’au {to.ToString("d MMMM yyyy", culture)}.";
        }

        var from = ReportPeriodHelper.ConvertToLocalTime(metadata.From.Value, timeZone);
        if (!metadata.To.HasValue)
            return $"Période historique analysée : à partir du {from.ToString("d MMMM yyyy", culture)}, sans borne supérieure.";

        var endUtc = metadata.To.Value.AddTicks(-1);
        var inclusiveTo = ReportPeriodHelper.ConvertToLocalTime(endUtc, timeZone);
        return $"Période historique analysée : du {from.ToString("d MMMM yyyy", culture)} au {inclusiveTo.ToString("d MMMM yyyy", culture)}.";
    }

    private static void AddDurationEvidence(ICollection<string> facts, string label, double? value)
    {
        if (value is double number && double.IsFinite(number) && number >= 0)
            facts.Add($"{label} : {number.ToString("N2", CultureInfo.GetCultureInfo("fr-FR"))} min");
    }

    private static void AddCountEvidence(ICollection<string> facts, int count, string label)
    {
        if (count >= 0)
            facts.Add($"{FormatNumber(count)} {label}");
    }

    private static string FormatPercent(double value) =>
        $"{value.ToString("N2", CultureInfo.GetCultureInfo("fr-FR"))} %";

    private static string FormatNumber(int value) =>
        value.ToString("N0", CultureInfo.GetCultureInfo("fr-FR"));

    private static string FormatPredictiveAsOf(DateTime value) =>
        value.ToUniversalTime().ToString("d MMMM yyyy 'à' HH:mm 'UTC'", CultureInfo.GetCultureInfo("fr-FR"));

    private static string ResolvePriority(string state, ReportFindingDto finding)
    {
        return state is "HIGH_EXPOSURE" or "CRITICAL_DOMINANT" or "SEVERE_UNFAVORABLE" or "SEVERE_BACKLOG" or "SEVERE_TAIL" or "SEVERE_CONCENTRATION" or "SEVERELY_DEGRADED_COMPLIANCE"
            && !string.Equals(finding.DataNature, "PREDICTED", StringComparison.OrdinalIgnoreCase)
            ? "HIGH"
            : "MEDIUM";
    }

    private static IReadOnlyList<string> ResolveRecommendationStates(ReportFindingDto finding)
    {
        if (finding.FindingType == "CURRENT_SLA_RISK" &&
            HasNumericCurrentSlaMetrics(finding))
        {
            var riskRate = finding.Rate ?? 0d;
            var criticalShare = CriticalShare(finding);

            if (riskRate < 20d)
                return Array.Empty<string>();

            var state = criticalShare >= 60d
                ? "CRITICAL_DOMINANT"
                : riskRate >= 40d
                    ? "HIGH_EXPOSURE"
                    : "MATERIAL_EXPOSURE";

            return [state];
        }

        return [ResolveRecommendationState(finding)];
    }

    private static bool HasNumericCurrentSlaMetrics(ReportFindingDto finding) =>
        finding.Rate.HasValue || finding.Numerator > 0 || finding.SecondaryCount > 0;

    private static string ResolveRecommendationState(ReportFindingDto finding)
    {
        if (!string.IsNullOrWhiteSpace(finding.FindingState))
            return finding.FindingState;

        return finding.FindingType switch
        {
            "CURRENT_SLA_RISK" when finding.Rate >= 40d && CriticalShare(finding) < 60d => "HIGH_EXPOSURE",
            "CURRENT_SLA_RISK" when finding.Rate >= 20d && CriticalShare(finding) >= 60d => "CRITICAL_DOMINANT",
            "CURRENT_SLA_RISK" => "MATERIAL_EXPOSURE",
            "HISTORICAL_SLA_DEGRADATION" when finding.PopulationCount < 30 => "INSUFFICIENT_DATA",
            "HISTORICAL_SLA_DEGRADATION" when 100d - (finding.Rate ?? 0d) >= 95d => "STRONG_COMPLIANCE",
            "HISTORICAL_SLA_DEGRADATION" when 100d - (finding.Rate ?? 0d) >= 85d => "ACCEPTABLE_COMPLIANCE",
            "HISTORICAL_SLA_DEGRADATION" when 100d - (finding.Rate ?? 0d) >= 70d => "DEGRADED_COMPLIANCE",
            "HISTORICAL_SLA_DEGRADATION" => "SEVERELY_DEGRADED_COMPLIANCE",
            "REAL_SATISFACTION_ISSUE" when
                (finding.NoteCount > 0 ? finding.NoteCount : finding.PopulationCount) < 30 => "INSUFFICIENT_DATA",
            "REAL_SATISFACTION_ISSUE" when finding.Rate >= 40d => "SEVERE_UNFAVORABLE",
            "REAL_SATISFACTION_ISSUE" when finding.Rate >= 20d => "MATERIAL_UNFAVORABLE",
            "PREDICTED_SATISFACTION_SIGNAL" when finding.PopulationCount < 30 => "INSUFFICIENT_DATA",
            "PREDICTED_SATISFACTION_SIGNAL" when finding.Rate >= 40d => "SEVERE_UNFAVORABLE",
            "PREDICTED_SATISFACTION_SIGNAL" => "MATERIAL_UNFAVORABLE",
            "ACTIVITY_BACKLOG_GAP" when finding.PopulationCount == 0 => "INSUFFICIENT_DATA",
            "ACTIVITY_BACKLOG_GAP" when finding.Rate >= 20d => "SEVERE_BACKLOG",
            "ACTIVITY_BACKLOG_GAP" => "MATERIAL_BACKLOG",
            "RESOLUTION_TAIL" when finding.Rate >= 2d => "SEVERE_TAIL",
            "RESOLUTION_TAIL" => "MATERIAL_TAIL",
            "CATEGORY_CONCENTRATION" when finding.PopulationCount < 30 => "INSUFFICIENT_DATA",
            "CATEGORY_CONCENTRATION" when finding.Rate >= 50d => "SEVERE_CONCENTRATION",
            "CATEGORY_CONCENTRATION" => "MATERIAL_CONCENTRATION",
            "WORKLOAD_OVERLOAD_SIGNAL" when finding.PopulationCount < 10 => "INSUFFICIENT_DATA",
            "WORKLOAD_OVERLOAD_SIGNAL" when finding.Rate >= 2d => "SEVERE_CONCENTRATION",
            "WORKLOAD_OVERLOAD_SIGNAL" when finding.Rate >= 1.5d => "MATERIAL_CONCENTRATION",
            "WORKLOAD_OVERLOAD_SIGNAL" => "BALANCED",
            _ => "NONE"
        };
    }

    private static string ResolveActionPlanState(string state, ReportFindingDto finding) =>
        finding.FindingType == "WORKLOAD_OVERLOAD_SIGNAL"
            ? state switch
            {
                "MATERIAL_CONCENTRATION" or "SEVERE_CONCENTRATION" => "WORKLOAD_REVIEW",
                _ => "NONE"
            }
            : state switch
            {
                "MATERIAL_EXPOSURE" => "PREDICTIVE_SLA_REVIEW",
                "HIGH_EXPOSURE" => "SLA_HIGH_RISK_REVIEW",
                "CRITICAL_DOMINANT" => "CRITICAL_SLA_REVIEW",
                "SEVERELY_DEGRADED_COMPLIANCE" => "SLA_CORRECTIVE_ACTION",
                "DEGRADED_COMPLIANCE" => "SLA_REVIEW",
                "MATERIAL_UNFAVORABLE" when finding.FindingType == "REAL_SATISFACTION_ISSUE" => "SATISFACTION_REVIEW",
                "SEVERE_UNFAVORABLE" when finding.FindingType == "REAL_SATISFACTION_ISSUE" => "SATISFACTION_CORRECTIVE_ACTION",
                "MATERIAL_UNFAVORABLE" or "SEVERE_UNFAVORABLE" => "PREDICTION_SATISFACTION_REVIEW",
                "MATERIAL_BACKLOG" => "FLOW_REVIEW",
                "SEVERE_BACKLOG" => "BACKLOG_CORRECTIVE_ACTION",
                "MATERIAL_TAIL" => "RESOLUTION_REVIEW",
                "SEVERE_TAIL" => "RESOLUTION_CORRECTIVE_ACTION",
                "MATERIAL_CONCENTRATION" => "CATEGORY_REVIEW",
                "SEVERE_CONCENTRATION" => "CATEGORY_CORRECTIVE_ACTION",
                _ => "NONE"
            };

    private static double CriticalShare(ReportFindingDto finding) =>
        finding.Numerator <= 0 ? 0d : (double)finding.SecondaryCount / finding.Numerator * 100d;
}

public sealed record ReportRecommendationGenerationResult(
    IReadOnlyList<ReportRecommendationDto> Recommendations,
    IReadOnlyList<ReportPolicyBlockedRecommendationDto> PolicyBlockedRecommendations);
