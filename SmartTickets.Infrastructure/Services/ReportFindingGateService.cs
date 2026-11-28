using System.Globalization;
using SmartTickets.Core.DTOs.Report;
using SmartTickets.Core.Narrative;
using SmartTickets.Infrastructure.RuleEngine;

namespace SmartTickets.Infrastructure.Services;

public sealed class ReportFindingGateService
{
    private readonly FindingGate _gate;

    public ReportFindingGateService(INarrativePolicyRegistry? policies = null)
    {
        _gate = new FindingGate(policies ?? new ProjectPolicyRegistry());
    }

    public IReadOnlyList<ReportFindingDto> Evaluate(RuleEngineResult ruleResult)
    {
        ArgumentNullException.ThrowIfNull(ruleResult);

        return ruleResult.FindingCandidates.Select(candidate =>
        {
            // A demonstrated finding is descriptive output. BD policies are
            // intentionally deferred to recommendation/action-plan generation.
            var finding = _gate.EvaluateDescriptive(
                candidate.Fact,
                candidate.Statement,
                candidate.RequiredPolicies);
            return new ReportFindingDto
            {
                Id = $"FINDING_{candidate.Fact.Id}",
                SourceFactId = finding.SourceFactId,
                Statement = finding.Statement,
                Status = FormatStatus(finding.Status),
                State = FormatStatus(finding.Status),
                StatusReason = finding.Reason,
                RequiredPolicies = finding.RequiredPolicies.ToList(),
                DataNature = candidate.Fact.DataNature.ToString().ToUpperInvariant(),
                SourceId = $"report.finding.FINDING_{candidate.Fact.Id}",
                EvidenceIds = BuildEvidenceIds(candidate.Fact),
                Title = candidate.Fact.Id,
                SemanticCategory = candidate.Fact.DataNature == SmartTickets.Core.Narrative.DataNature.Predicted
                    ? "PREDICTIVE_SIGNAL"
                    : "MATERIAL_ANALYTICAL_FINDING"
            };
        }).ToList();
    }

    public IReadOnlyList<ReportFindingDto> AdaptInsights(
        IReadOnlyList<ReportInsightDto> insights,
        ReportMetadataDto? metadata = null)
    {
        ArgumentNullException.ThrowIfNull(insights);

        return insights
            .Where(insight => insight.Status is "AVAILABLE" or "PARTIAL")
            .Where(insight => insight.EvidenceIds.Count > 0 || !string.IsNullOrWhiteSpace(insight.Evidence))
            .Where(insight => !string.Equals(
                insight.FindingState,
                "INSUFFICIENT_DATA",
                StringComparison.OrdinalIgnoreCase))
            .Where(IsAnalyticalFinding)
            .Select(insight => new ReportFindingDto
            {
                Id = $"FINDING_INSIGHT_{insight.Id}",
                SourceFactId = insight.Id,
                Title = ResolveTitle(insight),
                Statement = BuildStatement(insight),
                Status = insight.Status,
                State = insight.FindingState,
                StatusReason = "MATERIAL_OR_PREDICTIVE_FINDING",
                DataNature = string.IsNullOrWhiteSpace(insight.DataNature) ? "DERIVED" : insight.DataNature,
                SourceId = insight.SourceId,
                EvidenceIds = insight.EvidenceIds.ToList(),
                RequiredPolicies = RequiredPoliciesFor(insight.FindingType),
                SemanticCategory = insight.SemanticCategory,
                FindingType = insight.FindingType,
                FindingState = insight.FindingState,
                Population = insight.Population,
                Category = insight.Category,
                PopulationCount = insight.PopulationCount,
                NoteCount = insight.NoteCount,
                Numerator = insight.Numerator,
                CompliantCount = insight.CompliantCount,
                SecondaryCount = insight.SecondaryCount,
                Rate = insight.Rate,
                Comparison = BuildComparison(insight),
                Interpretation = BuildInterpretation(insight),
                Limitation = BuildLimitation(insight),
                MetricToMonitor = BuildMetric(insight),
                AverageMinutes = insight.AverageMinutes,
                MedianMinutes = insight.MedianMinutes,
                P25Minutes = insight.P25Minutes,
                P75Minutes = insight.P75Minutes,
                P90Minutes = insight.P90Minutes,
                PredictiveAsOf = insight.PredictiveAsOf,
                HistoricalPeriodFrom = insight.FindingType is "CURRENT_SLA_RISK" or "PREDICTED_SATISFACTION_SIGNAL"
                    ? null
                    : metadata?.From,
                HistoricalPeriodTo = insight.FindingType is "CURRENT_SLA_RISK" or "PREDICTED_SATISFACTION_SIGNAL"
                    ? null
                    : metadata?.To,
                PopulationLabel = BuildPopulationLabel(insight)
            })
            .ToList();
    }

    private static bool IsAnalyticalFinding(ReportInsightDto insight)
    {
        if (insight.Family is not ("ANALYTIC" or "PREDICTIVE") ||
            string.IsNullOrWhiteSpace(insight.Type))
            return false;

        var expectedFindingType = insight.Type switch
        {
            "ANALYTIC_CONTRIBUTION" => "CATEGORY_CONCENTRATION",
            "ANALYTIC_RESOLUTION" => "RESOLUTION_TAIL",
            "ANALYTIC_SLA" => "HISTORICAL_SLA_DEGRADATION",
            "ANALYTIC_SATISFACTION" => "REAL_SATISFACTION_ISSUE",
            "PREDICTIVE_SLA_RISK" => "CURRENT_SLA_RISK",
            "PREDICTIVE_SATISFACTION" => "PREDICTED_SATISFACTION_SIGNAL",
            _ => null
        };
        if (!string.Equals(insight.FindingType, expectedFindingType, StringComparison.Ordinal))
            return false;

        if (insight.Family == "PREDICTIVE")
            return string.Equals(insight.SemanticCategory, "PREDICTIVE_SIGNAL", StringComparison.Ordinal);

        return insight.SemanticCategory is "MATERIAL_ANALYTICAL_FINDING" or "DATA_AVAILABILITY_NOTE";
    }

    internal static List<string> RequiredPoliciesFor(string findingType)
    {
        var policies = findingType switch
        {
            "ACTIVITY_BACKLOG_GAP" => new[] { "BD-04" },
            "CATEGORY_CONCENTRATION" => new[] { "BD-05" },
            "CURRENT_SLA_RISK" => new[] { "BD-08" },
            "HISTORICAL_SLA_DEGRADATION" or "RESOLUTION_TAIL" => new[] { "BD-06" },
            "REAL_SATISFACTION_ISSUE" or "PREDICTED_SATISFACTION_SIGNAL" => new[] { "BD-07" },
            "WORKLOAD_OVERLOAD_SIGNAL" => new[] { "BD-04", "BD-05" },
            _ => Array.Empty<string>()
        };

        return new[] { "BD-01", "BD-02" }.Concat(policies).ToList();
    }

    private static string ResolveTitle(ReportInsightDto insight) =>
        insight.FindingType switch
        {
            "CURRENT_SLA_RISK" => "Prédictions de risque SLA courant",
            "ACTIVITY_BACKLOG_GAP" => "Écart entre créations et clôtures",
            "RESOLUTION_TAIL" => "Durées de résolution observées",
            "HISTORICAL_SLA_DEGRADATION" => "Conformité SLA historique observée",
            "CATEGORY_CONCENTRATION" => "Catégorie avec la contribution la plus élevée",
            "REAL_SATISFACTION_ISSUE" => "Notes historiques enregistrées défavorables",
            "PREDICTED_SATISFACTION_SIGNAL" => "Signal prédictif de satisfaction défavorable",
            _ => insight.Title
        };

    private static string BuildStatement(ReportInsightDto insight)
    {
        return insight.FindingType switch
        {
            "CURRENT_SLA_RISK" => insight.PredictiveAsOf is DateTime asOf
                ? $"{insight.Numerator} verdicts prédictifs SLA positifs sur {insight.PopulationCount} prédictions réussies au {asOf:dd MMMM yyyy à HH:mm}."
                : $"{insight.Numerator} verdicts prédictifs SLA positifs sur {insight.PopulationCount} prédictions réussies.",
            "ACTIVITY_BACKLOG_GAP" => $"L'écart observé entre les tickets créés et clôturés atteint {insight.Numerator} tickets{FormatPercent(insight.Rate)} sur la population analysée.",
            "CATEGORY_CONCENTRATION" => BuildCategoryStatement(insight),
            "RESOLUTION_TAIL" => BuildResolutionStatement(insight),
            "HISTORICAL_SLA_DEGRADATION" => BuildHistoricalSlaStatement(insight),
            "REAL_SATISFACTION_ISSUE" => $"Sur {insight.NoteCount} notes réellement enregistrées, {insight.Numerator} sont défavorables{FormatPercent(insight.Rate)}.",
            "PREDICTED_SATISFACTION_SIGNAL" => $"La prédiction de satisfaction défavorable concerne {insight.Numerator} prédictions réussies sur {insight.PopulationCount}{FormatPercent(insight.Rate)}; ce signal est prédictif.",
            _ => insight.Statement
        };
    }

    private static string BuildComparison(ReportInsightDto insight) =>
        insight.FindingType switch
        {
            "CURRENT_SLA_RISK" => string.Empty,
            "ACTIVITY_BACKLOG_GAP" => "Comparaison entre les créations et les clôtures observées sur la période.",
            "RESOLUTION_TAIL" => BuildResolutionComparison(insight),
            "HISTORICAL_SLA_DEGRADATION" => string.Empty,
            _ => string.Empty
        };

    private static string BuildInterpretation(ReportInsightDto insight) =>
        insight.FindingType switch
        {
            "CURRENT_SLA_RISK" => "Ce résultat décrit une exposition prédictive actuelle et non des dépassements SLA déjà constatés.",
            "ACTIVITY_BACKLOG_GAP" => "L'écart signale un déséquilibre de flux à suivre; il ne permet pas d'identifier sa cause.",
            "RESOLUTION_TAIL" => BuildResolutionInterpretation(insight),
            "HISTORICAL_SLA_DEGRADATION" => "Les taux décrivent la conformité et les dépassements observés dans la population SLA historique; aucune cause n'est inférée.",
            "CATEGORY_CONCENTRATION" => "Cette catégorie est la plus représentée dans la population observée; sa part ne prouve ni surcharge ni difficulté organisationnelle.",
            "REAL_SATISFACTION_ISSUE" => "Cette mesure décrit uniquement les notes réellement enregistrées.",
            "PREDICTED_SATISFACTION_SIGNAL" => "Le signal est prédictif et ne remplace pas les notes de satisfaction enregistrées.",
            _ => string.Empty
        };

    private static string BuildLimitation(ReportInsightDto insight) =>
        insight.FindingType is "CURRENT_SLA_RISK" or "PREDICTED_SATISFACTION_SIGNAL"
            ? "La prédiction courante ne constitue pas un historique et ne permet pas d'inférer une cause."
            : "Le constat ne permet pas, à lui seul, d'identifier une cause.";

    private static string BuildMetric(ReportInsightDto insight) =>
        insight.FindingType switch
        {
            "CURRENT_SLA_RISK" => "Verdicts positifs parmi les prédictions SLA réussies",
            "ACTIVITY_BACKLOG_GAP" => "Closure rate et écart créations-clôtures",
            "RESOLUTION_TAIL" => "Durée moyenne, médiane et 90e percentile",
            "HISTORICAL_SLA_DEGRADATION" => "Taux de conformité SLA historique observé",
            "REAL_SATISFACTION_ISSUE" => "Part des notes réelles défavorables",
            "PREDICTED_SATISFACTION_SIGNAL" => "Part des prédictions de satisfaction inférieures à 3",
            "CATEGORY_CONCENTRATION" => "Part de la catégorie la plus représentée",
            _ => "Évolution du constat sur la prochaine période"
        };

    private static string BuildResolutionStatement(ReportInsightDto insight)
    {
        return IsValidDuration(insight.AverageMinutes) && IsValidDuration(insight.MedianMinutes)
            ? BuildResolutionComparison(insight)
            : "Les mesures disponibles ne permettent pas d’établir une relation moyenne-médiane.";
    }

    private static string BuildResolutionComparison(ReportInsightDto insight)
    {
        if (insight.AverageMinutes is not double average ||
            insight.MedianMinutes is not double median ||
            !double.IsFinite(average) ||
            !double.IsFinite(median) ||
            average < 0 ||
            median < 0)
        {
            return "La comparaison moyenne-médiane n'est pas disponible.";
        }

        var relation = average.CompareTo(median) switch
        {
            > 0 => "supérieure",
            < 0 => "inférieure",
            _ => "égale"
        };
        return $"La durée moyenne ({FormatNumber(average)} min) est {relation} à la médiane ({FormatNumber(median)} min).";
    }

    private static string BuildResolutionInterpretation(ReportInsightDto insight)
    {
        if (insight.MedianMinutes is not double median ||
            insight.P90Minutes is not double p90 ||
            !double.IsFinite(median) ||
            !double.IsFinite(p90) ||
            median <= 0 ||
            p90 < 0)
        {
            return "Le rapport entre le 90e percentile et la médiane n'est pas calculable avec les mesures disponibles.";
        }

        var ratio = p90 / median;
        return double.IsFinite(ratio)
            ? $"Le 90e percentile représente {FormatNumber(ratio)} fois la médiane; ce rapport décrit les mesures sans définir un seuil de gravité."
            : "Le rapport entre le 90e percentile et la médiane n'est pas calculable avec les mesures disponibles.";
    }

    private static bool IsValidDuration(double? value) =>
        value is double number && double.IsFinite(number) && number >= 0;

    private static string BuildHistoricalSlaStatement(ReportInsightDto insight)
    {
        if (insight.PopulationCount <= 0 ||
            insight.CompliantCount < 0 ||
            insight.Numerator < 0 ||
            insight.CompliantCount + (long)insight.Numerator != insight.PopulationCount)
        {
            return "Les comptes SLA historiques fournis ne permettent pas de calculer des taux cohérents.";
        }

        return "Les taux de conformité et de dépassement décrivent la cohorte SLA historique observée.";
    }

    private static string BuildCategoryStatement(ReportInsightDto insight)
    {
        var category = string.IsNullOrWhiteSpace(insight.Category) ? "La catégorie la plus représentée" : insight.Category;
        return $"{category} présente la contribution observée la plus élevée parmi les catégories.";
    }

    private static string BuildPopulationLabel(ReportInsightDto insight) =>
        insight.FindingType switch
        {
            "RESOLUTION_TAIL" => $"{FormatNumber(insight.PopulationCount)} tickets clôturés avec une durée valide",
            "HISTORICAL_SLA_DEGRADATION" => $"{FormatNumber(insight.PopulationCount)} tickets éligibles au SLA historique",
            "REAL_SATISFACTION_ISSUE" => $"{FormatNumber(insight.NoteCount)} notes enregistrées sur {FormatNumber(insight.PopulationCount)} tickets clôturés éligibles",
            "CATEGORY_CONCENTRATION" => $"{FormatNumber(insight.PopulationCount)} tickets analysés",
            "CURRENT_SLA_RISK" => $"{FormatNumber(insight.PopulationCount)} tickets ouverts éligibles à la prédiction SLA",
            "PREDICTED_SATISFACTION_SIGNAL" => $"{FormatNumber(insight.PopulationCount)} tickets ouverts éligibles à la prédiction de satisfaction",
            "ACTIVITY_BACKLOG_GAP" => $"{FormatNumber(insight.PopulationCount)} tickets de la période analysée",
            "WORKLOAD_OVERLOAD_SIGNAL" => $"{FormatNumber(insight.PopulationCount)} agents ou groupes observés",
            _ => string.Empty
        };

    private static string FormatPercent(double? value) =>
        value is double number && double.IsFinite(number) && number is >= 0 and <= 100
            ? $" ({FormatNumber(number)} %)"
            : string.Empty;

    private static string FormatNumber(double value) =>
        value.ToString("N2", CultureInfo.GetCultureInfo("fr-FR"));

    private static string FormatNumber(int value) =>
        value.ToString("N0", CultureInfo.GetCultureInfo("fr-FR"));

    private static List<string> BuildEvidenceIds(NarrativeFact fact)
    {
        var evidenceIds = new List<string>();
        if (!string.IsNullOrWhiteSpace(fact.Evidence.Id))
            evidenceIds.Add(fact.Evidence.Id);

        evidenceIds.AddRange(
            fact.Provenance.SourceFactIds
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.Ordinal));

        return evidenceIds
            .Distinct(StringComparer.Ordinal)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToList();
    }

    private static string FormatStatus(NarrativePublicationStatus status) =>
        status switch
        {
            NarrativePublicationStatus.NotAuthorized => "NOT_AUTHORIZED",
            NarrativePublicationStatus.NotAvailable => "NOT_AVAILABLE",
            _ => status.ToString().ToUpperInvariant()
        };
}
