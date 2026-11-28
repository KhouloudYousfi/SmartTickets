using System.Globalization;
using SmartTickets.Core.DTOs.Report;
using SmartTickets.Core.Interfaces;

namespace SmartTickets.Infrastructure.Services;

public sealed class ReportNarrativeService : IReportNarrativeService
{
    private readonly IReportNarrativeContextValidator _validator;
    private readonly INarrativeTemplateCatalog _templates;
    private readonly INarrativeClauseComposer _clauses;
    private readonly NarrativeClaimValidator _claims;
    private readonly INarrativeParagraphPlanner _paragraphPlanner;

    public ReportNarrativeService(
        IReportNarrativeContextValidator? validator = null,
        INarrativeTemplateCatalog? templates = null,
        INarrativeClauseComposer? clauses = null,
        NarrativeClaimValidator? claims = null,
        INarrativeParagraphPlanner? paragraphPlanner = null)
    {
        _validator = validator ?? new ReportNarrativeContextValidator();
        _templates = templates ?? new NarrativeTemplateCatalog();
        _clauses = clauses ?? new NarrativeClauseComposer();
        _claims = claims ?? new NarrativeClaimValidator();
        _paragraphPlanner = paragraphPlanner ?? new NarrativeParagraphPlanner();
    }

    public ReportNarrativeDto Generate(ReportNarrativeContextDto context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var errors = _validator.Validate(context);
        if (errors.Count > 0)
            throw new InvalidOperationException($"Invalid narrative context: {string.Join("; ", errors)}");

        var blocks = new List<ReportNarrativeBlockDto>();
        var order = 0;
        var total = FindKpi(context, "TotalTickets");
        var closed = FindKpi(context, "ClosedTickets");
        var closure = FindKpi(context, "ClosureRate");
        var average = FindKpi(context, "AverageResolutionTime");
        var median = FindKpi(context, "MedianResolutionTime");
        var p90 = FindKpi(context, "P90ResolutionTime");
        var historicalCompliance = FindKpi(context, "HistoricalSlaComplianceRate");

        Add(blocks, context, "executive-summary", "Context", "CONTEXT_PERIOD", "FactualClaim", "OBSERVED",
            PeriodVariables(context), [], ref order);
        AddKpi(blocks, context, "executive-summary", "Observation", "OBSERVED_VOLUME", "FactualClaim", total, ref order);
        AddKpi(blocks, context, "executive-summary", "Metric", "CLOSURE_RATE", "DerivedClaim", closure, ref order,
            ("cohortClosed", Value(closure?.Numerator)),
            ("cohortEligible", Value(closure?.PopulationCount)),
            ("rate", Value(closure)));
        AddKpi(blocks, context, "executive-summary", "Resolution", "RESOLUTION_METRIC", "DerivedClaim", average, ref order,
            ("average", Value(average)), ("median", Value(median)), ("p90", Value(p90)),
            ("population", Value(FindKpi(context, "ValidResolutionCount"))));
        AddKpi(blocks, context, "executive-summary", "Metric", "OBSERVED_SLA", "DerivedClaim", historicalCompliance, ref order,
            ("eligible", Value(FindKpi(context, "HistoricalSlaEligible"))),
            ("compliant", Value(FindKpi(context, "HistoricalSlaCompliant"))),
            ("breached", Value(FindKpi(context, "HistoricalSlaBreached"))),
            ("rate", Value(historicalCompliance)));
        AddPredictive(blocks, context, "executive-summary", "PredictionCaveat", "PREDICTIVE_SIGNAL",
            Value(FindKpi(context, "predictive-sla-eligible")), ref order);

        Add(blocks, context, "activity", "Context", "CONTEXT_PERIOD", "FactualClaim", "OBSERVED",
            PeriodVariables(context), [], ref order, SectionStatus(context, "activity"));
        AddKpi(blocks, context, "activity", "Observation", "OBSERVED_VOLUME", "FactualClaim", total, ref order);
        AddKpi(blocks, context, "activity", "Comparison", "CLOSURE_RATE", "DerivedClaim", closure, ref order,
            ("cohortClosed", Value(closure?.Numerator)),
            ("cohortEligible", Value(closure?.PopulationCount)),
            ("rate", Value(closure)));
        Add(blocks, context, "resolution-time", "Metric", "RESOLUTION_METRIC", "DerivedClaim", "DERIVED",
            Variables(("average", Value(average)), ("median", Value(median)), ("p90", Value(p90)),
                ("population", Value(FindKpi(context, "ValidResolutionCount")))),
            EvidenceForKpi(context, "AverageResolutionTime"), ref order, SectionStatus(context, "performance"));
        Add(blocks, context, "historical-sla", "Context", "CONTEXT_PERIOD", "FactualClaim", "OBSERVED",
            PeriodVariables(context), [], ref order, SectionStatus(context, "historical-sla"));
        AddKpi(blocks, context, "historical-sla", "Observation", "OBSERVED_SLA", "DerivedClaim", historicalCompliance, ref order,
            ("eligible", Value(FindKpi(context, "HistoricalSlaEligible"))),
            ("compliant", Value(FindKpi(context, "HistoricalSlaCompliant"))),
            ("breached", Value(FindKpi(context, "HistoricalSlaBreached"))),
            ("rate", Value(historicalCompliance)));

        AddPredictive(blocks, context, "current-sla-intelligence", "Observation", "PREDICTIVE_SIGNAL",
            Value(FindKpi(context, "predictive-sla-eligible")), ref order);
        Add(blocks, context, "current-sla-intelligence", "Detail", "CURRENT_SLA_DETAIL", "PredictiveClaim", "PREDICTED",
            Variables(
                ("eligible", Value(FindKpi(context, "predictive-sla-eligible"))),
                ("succeeded", Value(FindKpi(context, "predictive-sla-succeeded"))),
                ("risk", Value(FindKpi(context, "predictive-sla-high-critical"))),
                ("rate", Value(FindKpi(context, "PredictiveSlaRiskRate"))),
                ("critical", Value(FindKpi(context, "predictive-sla-critical"))),
                ("criticalRisk", Value(FindKpi(context, "predictive-sla-critical-risk"))),
                ("high", Value(FindKpi(context, "predictive-sla-high"))),
                ("coverage", Value(FindKpi(context, "predictive-sla-coverage"))),
                ("failures", Value(FindKpi(context, "predictive-sla-failures")))),
            EvidenceForKpi(context, "PredictiveSlaRiskRate"), ref order,
            SectionStatus(context, "current-sla-intelligence"));
        Add(blocks, context, "current-sla-intelligence", "PredictionCaveat", "PREDICTION_CAVEAT", "PredictiveClaim", "PREDICTED",
            Variables(), EvidenceForKpi(context, "PredictiveSlaRiskRate"), ref order, SectionStatus(context, "current-sla-intelligence"));
        Add(blocks, context, "real-satisfaction-notes", "Context", "CONTEXT_PERIOD", "FactualClaim", "OBSERVED",
            PeriodVariables(context), [], ref order);
        AddKpi(blocks, context, "real-satisfaction-notes", "Observation", "SATISFACTION_OBSERVED", "DerivedClaim",
            FindKpi(context, "RealSatisfactionAverage"), ref order,
            ("population", Value(FindKpi(context, "RealSatisfactionPopulation"))),
            ("average", Value(FindKpi(context, "RealSatisfactionAverage"))));
        Add(blocks, context, "predicted-satisfaction", "Context", "CONTEXT_PERIOD", "FactualClaim", "OBSERVED",
            PeriodVariables(context), [], ref order);
        AddPredictive(blocks, context, "predicted-satisfaction", "Observation", "SATISFACTION_PREDICTED",
            context.PredictiveSatisfactionPredictionsSucceeded.ToString(), ref order,
            "PredictedSatisfactionAverage");
        var workloadTable = context.Tables.FirstOrDefault(item => item.TableId == "agent-workload");
        var topAgents = workloadTable?.KeyAggregates.Count > 0
            ? string.Join(", ", workloadTable.KeyAggregates)
            : "aucun agent avec volume disponible";
        Add(blocks, context, "workload", "Observation", "WORKLOAD_SCOPE", "FactualClaim", "OBSERVED",
            Variables(("scope", "agents de la population filtrée"),
                ("population", (workloadTable?.RowCount ?? 0).ToString()),
                ("topAgents", topAgents)),
            workloadTable?.EvidenceIds ?? [], ref order,
            SectionStatus(context, "workload"));
        Add(blocks, context, "workload", "Context", "CONTEXT_PERIOD", "FactualClaim", "OBSERVED",
            PeriodVariables(context), [], ref order);
        Add(blocks, context, "topsis", "Context", "CONTEXT_PERIOD", "FactualClaim", "OBSERVED",
            PeriodVariables(context), [], ref order);
        Add(blocks, context, "topsis", "Interpretation", "TOPSIS_SCOPE", "FactualClaim", "DERIVED",
            Variables(("eligible", context.Topsis.EligibleForRanking.ToString())), EvidenceForTable(context, "topsis-ranking"), ref order,
            SectionStatus(context, "topsis"));
        Add(blocks, context, "findings-recommendations", "Observation", "GATED_FINDING", "FactualClaim", "DERIVED",
            Variables(("count", context.Findings.Count(finding => finding.Status is "AVAILABLE" or "PARTIAL" or "PUBLISHED").ToString())),
            context.Findings.SelectMany(item => item.EvidenceIds).Distinct().ToList(), ref order,
            SectionStatus(context, "recommendations"));
        foreach (var finding in context.Findings.Where(finding =>
                     finding.Status is "AVAILABLE" or "PARTIAL" or "PUBLISHED"))
        {
            AddFindingNarrative(blocks, context, finding, ref order);
        }
        Add(blocks, context, "action-plan", "Qualification", "GATED_ACTION_PLAN", "FactualClaim", "DERIVED",
            Variables(("count", context.ActionPlan.Count.ToString())),
            context.ActionPlan.SelectMany(item => item.EvidenceIds).Distinct().ToList(), ref order,
            SectionStatus(context, "action-plan"));
        var methodologyVariables = PeriodVariables(context);
        methodologyVariables["timezone"] = context.Metadata.TimeZone;
        methodologyVariables["predictiveScope"] = context.Populations
            .FirstOrDefault(item => item.PopulationType == "CURRENT_SLA_ELIGIBLE_PREDICTIVE_TICKETS")?.PopulationType
            ?? "population SLA éligible";
        methodologyVariables["satisfactionPredictiveScope"] = context.Populations
            .FirstOrDefault(item => item.PopulationType == "CURRENT_PREDICTED_SATISFACTION_POPULATION")?.PopulationType
            ?? "population de tickets ouverts admissible à la prédiction de satisfaction";
        methodologyVariables["predictiveAsOf"] = context.PredictiveAsOf.HasValue
            ? FormatReportDateTime(context.PredictiveAsOf.Value, context.Metadata.TimeZone)
            : "non disponible";
        methodologyVariables["limitations"] = "les prédictions ne peuvent pas établir une tendance historique; leur couverture doit être vérifiée et les indicateurs seuls ne permettent pas d'inférer une cause";
        Add(blocks, context, "methodology-limitations", "Limitation", "METHODOLOGY_SCOPE", "FactualClaim", "DERIVED",
            methodologyVariables,
            EvidenceForSection(context, "methodology", "limitations"), ref order,
            SectionStatus(context, "methodology"));

        AddSectionAnalyses(blocks, context, total, closed, closure, average, median, p90, historicalCompliance, ref order);
        RemoveReplacedSectionBlocks(blocks);

        foreach (var section in context.Sections)
        {
            if (blocks.Any(block => block.SectionId == section.SectionId) ||
                HasSectionAnalysis(blocks, section.SectionId))
                continue;

            var sectionStatus = section.Status;
            var isKnownSection = section.SectionId is
                "executive-summary" or "activity" or "performance" or "resolution-time" or
                "historical-sla" or "sla-intelligence" or "current-sla-intelligence" or
                "satisfaction-real" or "real-satisfaction-notes" or
                "satisfaction-predicted" or "predicted-satisfaction" or "workload" or
                "topsis" or "methodology" or "limitations" or "methodology-limitations" or
                "recommendations" or "findings-recommendations" or "action-plan";
            if (!isKnownSection || sectionStatus is "NOT_AVAILABLE" or "INSUFFICIENT_DATA" or "FAILED")
            {
                Add(blocks, context, section.SectionId, "Qualification", "DESCRIPTIVE_SCOPE", "FactualClaim", "DERIVED",
                    Variables(("scope", section.SectionId.Replace('-', ' '))), section.EvidenceIds, ref order, sectionStatus);
            }
        }

        return new ReportNarrativeDto
        {
            Blocks = blocks.OrderBy(block => block.Order).ToList(),
            GeneratedAt = context.Metadata.GeneratedAt,
            Status = context.ExecutiveSummary.Status == "INSUFFICIENT_DATA"
                ? "NOT_AVAILABLE"
                : blocks.Any(block => (block.Status == "AVAILABLE" || block.Status == "PARTIAL") &&
                                         !string.IsNullOrWhiteSpace(block.RenderedText))
                    ? "AVAILABLE"
                    : "NOT_AVAILABLE"
        };
    }

    private void AddFindingNarrative(
        ICollection<ReportNarrativeBlockDto> blocks,
        ReportNarrativeContextDto context,
        ReportFindingDto finding,
        ref int order)
    {
        var state = string.IsNullOrWhiteSpace(finding.FindingState) ? finding.State : finding.FindingState;
        var clauses = new List<NarrativeClausePlan>
        {
            new(
                "finding.primary",
                "FINDING_DETAIL",
                Variables(("statement", finding.Statement)),
                "PRIMARY_FACT")
        };

        if (HasMeaningfulClause(finding.Comparison))
        {
            clauses.Add(new(
                "finding.comparison",
                "FINDING_DETAIL",
                Variables(("comparison", finding.Comparison)),
                "COMPARISON"));
        }

        if (HasMeaningfulClause(finding.Interpretation) &&
            !SemanticallyOverlaps(finding.Interpretation, finding.Statement))
        {
            clauses.Add(new(
                "finding.interpretation",
                "FINDING_DETAIL",
                Variables(("interpretation", finding.Interpretation)),
                "INTERPRETATION"));
        }

        if (ShouldPublishLimitation(finding) &&
            !SemanticallyOverlaps(finding.Limitation, finding.Interpretation))
        {
            clauses.Add(new(
                "finding.limitation",
                "FINDING_DETAIL",
                Variables(("limitation", finding.Limitation)),
                "LIMITATION"));
        }

        var plan = _paragraphPlanner.Plan(
            "findings-recommendations",
            "Finding",
            clauses,
            finding.EvidenceIds,
            finding.DataNature,
            state);
        AddPlanned(
            blocks,
            context,
            plan,
            ClaimForDataNature(finding.DataNature),
            ref order,
            SectionStatus(context, "recommendations"),
            "FINDING_DETAIL");
    }

            private static bool HasMeaningfulClause(string? value) =>
                !string.IsNullOrWhiteSpace(value) &&
                !value.Contains("non disponible", StringComparison.OrdinalIgnoreCase) &&
                !value.Contains("reste descriptif", StringComparison.OrdinalIgnoreCase) &&
                !value.StartsWith("Comparaison", StringComparison.OrdinalIgnoreCase);

            private static bool ShouldPublishLimitation(ReportFindingDto finding) =>
                HasMeaningfulClause(finding.Limitation) &&
                (finding.DataNature.Equals("PREDICTED", StringComparison.OrdinalIgnoreCase) ||
                 finding.FindingType is "CURRENT_SLA_RISK" or "HISTORICAL_SLA_DEGRADATION") &&
                !finding.Interpretation.Contains("cause", StringComparison.OrdinalIgnoreCase) &&
                !finding.Interpretation.Contains("prédict", StringComparison.OrdinalIgnoreCase);

            private static bool SemanticallyOverlaps(string? left, string? right)
            {
                if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
                    return false;

                var leftTokens = NormalizeSemanticTokens(left);
                var rightTokens = NormalizeSemanticTokens(right);
                return leftTokens.Count >= 3 &&
                       leftTokens.Intersect(rightTokens, StringComparer.Ordinal).Count() >= 3;
            }

            private static HashSet<string> NormalizeSemanticTokens(string value) =>
                value
                    .ToLowerInvariant()
                    .Split([' ', ',', '.', ';', ':', '(', ')', '\'', '’'], StringSplitOptions.RemoveEmptyEntries)
                    .Where(token => token.Length > 3)
                    .ToHashSet(StringComparer.Ordinal);

    private void AddSectionAnalyses(
        ICollection<ReportNarrativeBlockDto> blocks,
        ReportNarrativeContextDto context,
        ReportNarrativeKpiDto? total,
        ReportNarrativeKpiDto? closed,
        ReportNarrativeKpiDto? closure,
        ReportNarrativeKpiDto? average,
        ReportNarrativeKpiDto? median,
        ReportNarrativeKpiDto? p90,
        ReportNarrativeKpiDto? historicalCompliance,
        ref int order)
    {
        AddPlannedAnalysis(blocks, context, AnalyzeExecutiveSummary(context, total, closed, closure, average, median, p90, historicalCompliance), ref order);
        AddPlannedAnalysis(blocks, context, AnalyzeActivity(context, total, closed, closure), ref order);
        AddPlannedAnalysis(blocks, context, AnalyzeResolution(context, average, median, p90), ref order);
        AddPlannedAnalysis(blocks, context, AnalyzeHistoricalSla(context, historicalCompliance), ref order);
        AddCurrentSlaAnalysis(blocks, context, ref order);
        AddPlannedAnalysis(blocks, context, AnalyzeRealSatisfaction(context), ref order);
        AddPlannedAnalysis(blocks, context, AnalyzePredictedSatisfaction(context), ref order);
        AddPlannedAnalysis(blocks, context, AnalyzeWorkload(context), ref order);
        AddPlannedAnalysis(blocks, context, AnalyzeTopsis(context), ref order);
    }

    private NarrativeParagraphPlan AnalyzeExecutiveSummary(
        ReportNarrativeContextDto context,
        ReportNarrativeKpiDto? total,
        ReportNarrativeKpiDto? closed,
        ReportNarrativeKpiDto? closure,
        ReportNarrativeKpiDto? average,
        ReportNarrativeKpiDto? median,
        ReportNarrativeKpiDto? p90,
        ReportNarrativeKpiDto? historicalCompliance)
    {
        var resolutionInterpretation = "les durées disponibles ne permettent pas une comparaison valide";
        if (median?.Value is double medianValue && double.IsFinite(medianValue) && medianValue > 0d &&
            p90?.Value is double p90Value && double.IsFinite(p90Value) && p90Value >= 0d)
        {
            var tailRatio = p90Value / medianValue;
            var averageRelation = average?.Value is double averageValue && double.IsFinite(averageValue)
                ? $"la durée moyenne est {averageValue.CompareTo(medianValue) switch { > 0 => "supérieure", < 0 => "inférieure", _ => "égale" }} à la médiane"
                : "la durée moyenne n'est pas disponible pour comparaison";
            resolutionInterpretation = $"{averageRelation}; le P90 représente {FormatNumber(tailRatio)} fois la médiane. Ce rapport décrit les mesures sans définir un seuil de gravité.";
        }

        var predictiveInterpretation = "les prédictions complètent les observations enregistrées sans les remplacer";
        var riskCount = FindKpi(context, "predictive-sla-high-critical");
        var eligible = FindKpi(context, "predictive-sla-eligible");
        var riskRate = FindKpi(context, "PredictiveSlaRiskRate");
        var succeeded = FindKpi(context, "predictive-sla-succeeded");
        var failures = FindKpi(context, "predictive-sla-failures");
        var coverage = FindKpi(context, "predictive-sla-coverage");
        if (eligible?.Value is double population)
        {
            if (population <= 0d)
            {
                predictiveInterpretation = "aucun ticket n'est éligible à une prédiction SLA; aucun risque prédictif n'est interprétable";
            }
            else if (riskRate?.Status == "FAILED")
            {
                predictiveInterpretation = $"aucune prédiction SLA n'a abouti parmi les {population.ToString("0", CultureInfo.InvariantCulture)} tickets éligibles ({Value(failures)} échecs); aucun risque ne peut être conclu";
            }
            else if (riskRate is { Status: "AVAILABLE" or "PARTIAL", Value: double rate } &&
                     succeeded?.Value is double successCount &&
                     successCount > 0d &&
                     riskCount?.Value is double count)
            {
                var populationLabel = $"parmi les {successCount.ToString("0", CultureInfo.InvariantCulture)} prédictions SLA réussies sur {population.ToString("0", CultureInfo.InvariantCulture)} tickets éligibles";
                var result = $"{count.ToString("0", CultureInfo.InvariantCulture)} verdicts binaires positifs ({FormatNumber(rate)} % des prédictions réussies)";
                predictiveInterpretation = riskRate.Status == "PARTIAL"
                    ? $"{populationLabel}, {result}; couverture partielle de {Value(coverage)} % avec {Value(failures)} échec(s), sans extrapolation aux autres tickets éligibles"
                    : $"{populationLabel}, {result}; ce signal appelle une vérification, pas une constatation automatique";
            }
            else if (riskRate?.Status == "INSUFFICIENT_DATA")
            {
                predictiveInterpretation = "les prédictions SLA disponibles sont insuffisantes pour interpréter le risque";
            }
            else
            {
                predictiveInterpretation = "aucune prédiction SLA exploitable n'est disponible pour interpréter le risque";
            }
        }

        var clauses = new List<NarrativeClausePlan>
        {
            new("summary.volume", "EXECUTIVE_SUMMARY_VOLUME", Variables(
                ("tickets", Value(total)),
                ("closed", Value(closed)),
                ("active", Value(FindKpi(context, "ActiveTickets"))),
                ("cohortClosed", Value(closure?.Numerator)),
                ("cohortEligible", Value(closure?.PopulationCount)),
                ("rate", Value(closure))), "PRIMARY_FACT"),
            new("summary.resolution", "RESOLUTION_METRIC", Variables(("average", Value(average)), ("median", Value(median)), ("p90", Value(p90)), ("population", Value(FindKpi(context, "ValidResolutionCount")))), "KEY_METRIC"),
            new("summary.sla", "OBSERVED_SLA", Variables(("eligible", Value(FindKpi(context, "HistoricalSlaEligible"))), ("compliant", Value(FindKpi(context, "HistoricalSlaCompliant"))), ("breached", Value(FindKpi(context, "HistoricalSlaBreached"))), ("rate", Value(historicalCompliance))), "QUALIFICATION"),
            new("summary.resolution-interpretation", "INTERPRETATION", Variables(("text", resolutionInterpretation)), "INTERPRETATION"),
            new("summary.prediction-interpretation", "INTERPRETATION", Variables(("text", predictiveInterpretation)), "PREDICTIVE_INTERPRETATION")
        };
        return PlanAnalysis(context, "executive-summary", clauses, EvidenceForSection(context, "executive-summary"), "DERIVED", "AVAILABLE");
    }

    private NarrativeParagraphPlan AnalyzeActivity(ReportNarrativeContextDto context, ReportNarrativeKpiDto? total, ReportNarrativeKpiDto? closed, ReportNarrativeKpiDto? closure)
    {
        var active = FindKpi(context, "ActiveTickets");
        var state = StateForFinding(context, "ACTIVITY_BACKLOG_GAP");
        var clauses = new List<NarrativeClausePlan>
        {
            new("activity.current-status", "ACTIVITY_CURRENT_STATUS", Variables(
                ("tickets", Value(total)),
                ("closed", Value(closed)),
                ("active", Value(active))), "PRIMARY_FACT"),
        };
        if (closure?.Value is not null)
        {
            clauses.Add(new("activity.cohort-closure", "CLOSURE_RATE", Variables(
                ("cohortClosed", Value(closure.Numerator)),
                ("cohortEligible", Value(closure.PopulationCount)),
                ("rate", Value(closure))), "KEY_METRIC"));
        }
        return PlanAnalysis(context, "activity", clauses, EvidenceForSection(context, "activity"), "DERIVED", state);
    }

    private NarrativeParagraphPlan AnalyzeResolution(ReportNarrativeContextDto context, ReportNarrativeKpiDto? average, ReportNarrativeKpiDto? median, ReportNarrativeKpiDto? p90)
    {
        var state = StateForFinding(context, "RESOLUTION_TAIL");
        var clauses = new List<NarrativeClausePlan>
        {
            new("resolution.primary", "RESOLUTION_METRIC", Variables(("average", Value(average)), ("median", Value(median)), ("p90", Value(p90)), ("population", Value(FindKpi(context, "ValidResolutionCount")))), "PRIMARY_FACT"),
        };
        if (average?.Value is double averageValue && double.IsFinite(averageValue) && averageValue >= 0d &&
            median?.Value is double medianValue && double.IsFinite(medianValue) && medianValue >= 0d)
        {
            var relation = averageValue.CompareTo(medianValue) switch
            {
                > 0 => "supérieure",
                < 0 => "inférieure",
                _ => "égale"
            };
            clauses.Add(new(
                "resolution.comparison",
                "INTERPRETATION",
                Variables(("text", $"La durée moyenne ({FormatNumber(averageValue)} min) est {relation} à la médiane ({FormatNumber(medianValue)} min).")),
                "COMPARISON"));
        }
        if (median?.Value is double positiveMedian && double.IsFinite(positiveMedian) && positiveMedian > 0d &&
            p90?.Value is double p90Value && double.IsFinite(p90Value) && p90Value >= 0d)
        {
            var ratio = p90Value / positiveMedian;
            if (double.IsFinite(ratio))
            {
                clauses.Add(new(
                    "resolution.ratio",
                    "INTERPRETATION",
                    Variables(("text", $"Le 90e percentile représente {FormatNumber(ratio)} fois la médiane; ce rapport décrit les mesures sans établir un niveau de gravité.")),
                    "INTERPRETATION"));
            }
        }
        return PlanAnalysis(context, "resolution-time", clauses, EvidenceForKpi(context, "AverageResolutionTime"), "DERIVED", state);
    }

    private NarrativeParagraphPlan AnalyzeHistoricalSla(ReportNarrativeContextDto context, ReportNarrativeKpiDto? compliance)
    {
        var state = StateForFinding(context, "HISTORICAL_SLA_DEGRADATION");
        var clauses = new List<NarrativeClausePlan>
        {
            new("historical.primary", "OBSERVED_SLA", Variables(("eligible", Value(FindKpi(context, "HistoricalSlaEligible"))), ("compliant", Value(FindKpi(context, "HistoricalSlaCompliant"))), ("breached", Value(FindKpi(context, "HistoricalSlaBreached"))), ("rate", Value(compliance))), "PRIMARY_FACT"),
            new("historical.interpretation", "INTERPRETATION", Variables(("text", "la conformité mesurée ne permet pas d’attribuer les dépassements à une cause organisationnelle précise")), "INTERPRETATION"),
        };
        return PlanAnalysis(context, "historical-sla", clauses, EvidenceForSection(context, "historical-sla"), "DERIVED", state);
    }
    private NarrativeParagraphPlan AnalyzeRealSatisfaction(ReportNarrativeContextDto context)
    {
        var chart = context.Charts.FirstOrDefault(item => item.ChartId == "satisfaction-real-distribution");
        var dominant = chart?.DataPoints.OrderByDescending(item => item.Value).FirstOrDefault();
        var distribution = dominant is null ? "la distribution détaillée n’est pas disponible dans le périmètre courant" : $"la note dominante est {dominant.Label}, avec {FormatNumber(dominant.Value)} tickets";
        return PlanAnalysis(context, "real-satisfaction-notes",
            [
                new("satisfaction.real.primary", "SATISFACTION_OBSERVED", Variables(("population", Value(FindKpi(context, "RealSatisfactionPopulation"))), ("average", Value(FindKpi(context, "RealSatisfactionAverage")))), "PRIMARY_FACT"),
                new("satisfaction.real.distribution", "INTERPRETATION", Variables(("text", distribution)), "DISTRIBUTION")
            ],
            EvidenceForKpi(context, "RealSatisfactionAverage"), "DERIVED", StateForFinding(context, "REAL_SATISFACTION_ISSUE"));
    }

    private NarrativeParagraphPlan AnalyzePredictedSatisfaction(ReportNarrativeContextDto context)
    {
        var average = FindKpi(context, "PredictedSatisfactionAverage");
        return PlanAnalysis(context, "predicted-satisfaction",
            [
                new("satisfaction.predicted.primary", "SATISFACTION_PREDICTED", Variables(("population", context.PredictiveSatisfactionPredictionsSucceeded.ToString()), ("asOf", FormatPredictiveAsOf(context))), "PRIMARY_FACT"),
                new("satisfaction.predicted.qualification", "PREDICTED_SATISFACTION_CAVEAT", Variables(), "PREDICTIVE_CAVEAT"),
                new("satisfaction.predicted.limitation", "LIMITATION", Variables(("text", "la couverture et les éventuels échecs du modèle doivent être considérés avant toute lecture opérationnelle")), "LIMITATION")
            ],
            EvidenceForKpi(context, "PredictedSatisfactionAverage"), "PREDICTED", StateForFinding(context, "PREDICTED_SATISFACTION_SIGNAL"));
    }

    private NarrativeParagraphPlan AnalyzeWorkload(ReportNarrativeContextDto context)
    {
        var table = context.Tables.FirstOrDefault(item => item.TableId == "agent-workload");
        var aggregates = table is null || table.KeyAggregates.Count == 0
            ? "aucun volume détaillé disponible"
            : string.Join(", ", table.KeyAggregates.Select(FormatWorkloadAggregate));
        return PlanAnalysis(context, "workload",
            [
                new("workload.scope", "WORKLOAD_SCOPE", Variables(("scope", "agents ou groupes"), ("population", (table?.RowCount ?? 0).ToString()), ("topAgents", aggregates)), "POPULATION")
            ],
            table?.EvidenceIds ?? [], "OBSERVED", "OBSERVATION_ONLY");
    }

    private NarrativeParagraphPlan AnalyzeTopsis(ReportNarrativeContextDto context)
    {
        return PlanAnalysis(context, "topsis",
            [
                new("topsis.ranking", "TOPSIS_SCOPE", Variables(("eligible", context.Topsis.EligibleForRanking.ToString())), "PRIMARY_FACT"),
            ],
            EvidenceForTable(context, "topsis-ranking"), "DERIVED", "RANKING_SIGNAL");
    }

    private void AddPlannedAnalysis(
        ICollection<ReportNarrativeBlockDto> blocks,
        ReportNarrativeContextDto context,
        NarrativeParagraphPlan plan,
        ref int order)
    {
        var status = SectionStatus(context, plan.SectionId);
        if (status is "NOT_AVAILABLE" or "INSUFFICIENT_DATA" or "FAILED")
            return;

        var claim = plan.DataNature switch
        {
            "PREDICTED" => "PredictiveClaim",
            "OBSERVED" => "FactualClaim",
            _ => "DerivedClaim"
        };
        AddPlanned(blocks, context, plan, claim, ref order, status);
    }

    private NarrativeParagraphPlan PlanAnalysis(
        ReportNarrativeContextDto context,
        string sectionId,
        IReadOnlyList<NarrativeClausePlan> clauses,
        IReadOnlyCollection<string> evidence,
        string dataNature,
        string semanticState) =>
        _paragraphPlanner.Plan(sectionId, "Analysis", clauses, evidence, dataNature, semanticState);

    private static string StateForFinding(ReportNarrativeContextDto context, string findingType) =>
        context.Findings
            .FirstOrDefault(finding => string.Equals(finding.FindingType, findingType, StringComparison.OrdinalIgnoreCase) &&
                                       finding.Status is "AVAILABLE" or "PARTIAL" or "PUBLISHED")
            ?.FindingState ?? "OBSERVATION_ONLY";

    private void AddCurrentSlaAnalysis(
        ICollection<ReportNarrativeBlockDto> blocks,
        ReportNarrativeContextDto context,
        ref int order)
    {
        var status = SectionStatus(context, "current-sla-intelligence");
        if (status is "NOT_AVAILABLE" or "INSUFFICIENT_DATA" or "FAILED")
            return;

        var evidence = EvidenceForKpi(context, "PredictiveSlaRiskRate");
        var state = context.Findings
            .FirstOrDefault(finding => finding.FindingType == "CURRENT_SLA_RISK" &&
                                       finding.Status is "AVAILABLE" or "PARTIAL" or "PUBLISHED")
            ?.FindingState ?? "PREDICTION_UNAVAILABLE";
        var clauses = new List<NarrativeClausePlan>();
        var predictiveVariables = Variables(
            ("population", Value(FindKpi(context, "predictive-sla-eligible"))),
            ("asOf", FormatPredictiveAsOf(context)));
        clauses.Add(new("current-sla.primary", "PREDICTIVE_SIGNAL", predictiveVariables, "PRIMARY_FACT"));

        if (state is not "PREDICTION_UNAVAILABLE" and not "INSUFFICIENT_COVERAGE")
        {
            clauses.Add(new(
                "current-sla.composition",
                "CURRENT_SLA_DETAIL",
                Variables(
                    ("eligible", Value(FindKpi(context, "predictive-sla-eligible"))),
                    ("succeeded", Value(FindKpi(context, "predictive-sla-succeeded"))),
                    ("risk", Value(FindKpi(context, "predictive-sla-high-critical"))),
                    ("rate", Value(FindKpi(context, "PredictiveSlaRiskRate"))),
                    ("critical", Value(FindKpi(context, "predictive-sla-critical"))),
                    ("criticalRisk", Value(FindKpi(context, "predictive-sla-critical-risk"))),
                    ("high", Value(FindKpi(context, "predictive-sla-high"))),
                    ("coverage", Value(FindKpi(context, "predictive-sla-coverage"))),
                    ("failures", Value(FindKpi(context, "predictive-sla-failures")))),
                "COMPOSITION"));
        }
        clauses.Add(new("current-sla.caveat", "PREDICTION_CAVEAT", Variables(), "PREDICTIVE_CAVEAT"));

        var plan = _paragraphPlanner.Plan(
            "current-sla-intelligence",
            "Analysis",
            clauses,
            evidence,
            "PREDICTED",
            state);
        AddPlanned(blocks, context, plan, "PredictiveClaim", ref order, status);
    }

    private void AddPlanned(
        ICollection<ReportNarrativeBlockDto> blocks,
        ReportNarrativeContextDto context,
        NarrativeParagraphPlan plan,
        string claim,
        ref int order,
        string status,
        string outputTemplateId = "SECTION_ANALYSIS")
    {
        var renderedClauses = new List<string>();
        var variables = new Dictionary<string, string>(StringComparer.Ordinal);
        var allowed = true;
        foreach (var clause in plan.OrderedClauses)
        {
            var template = _templates.Get(clause.TemplateId);
            foreach (var item in clause.Variables)
                variables[item.Key] = item.Value;
            allowed &= _claims.IsAllowed(template, claim, status, plan.DataNature, plan.EvidenceReferences);
            if (allowed)
                renderedClauses.Add(_clauses.Compose(template, clause.Variables, $"{plan.ParagraphId}:{clause.ClauseFamily}"));
        }

        blocks.Add(new ReportNarrativeBlockDto
        {
            BlockId = $"{plan.SectionId}.analysis.{order}",
            SectionId = plan.SectionId,
            Role = plan.ParagraphRole,
            SemanticState = plan.SemanticState,
            TemplateFamily = "Analysis",
            TemplateId = outputTemplateId,
            Variables = variables,
            EvidenceReferences = plan.EvidenceReferences.ToList(),
            SourceFactIds = plan.EvidenceReferences.ToList(),
            DataNature = plan.DataNature,
            ClaimType = claim,
            Status = allowed ? status : "NOT_AVAILABLE",
            Order = order++,
            RenderedText = allowed ? string.Join(" ", renderedClauses) : string.Empty
        });
    }

    private static bool HasSectionAnalysis(IEnumerable<ReportNarrativeBlockDto> blocks, string sectionId) =>
        blocks.Any(block => block.SectionId == sectionId && block.TemplateId == "SECTION_ANALYSIS");

    private static void RemoveReplacedSectionBlocks(ICollection<ReportNarrativeBlockDto> blocks)
    {
        var analyticalSections = new HashSet<string>(StringComparer.Ordinal)
        {
            "executive-summary", "activity", "resolution-time", "historical-sla",
            "current-sla-intelligence", "real-satisfaction-notes", "predicted-satisfaction",
            "workload", "topsis"
        };

        var replacedBlocks = blocks
            .Where(block => analyticalSections.Contains(block.SectionId) &&
                           block.TemplateId != "SECTION_ANALYSIS")
            .ToList();

        foreach (var block in replacedBlocks)
            blocks.Remove(block);
    }

    private static string FormatNumber(double value)
    {
        var format = Math.Abs(value - Math.Round(value)) < 0.000001 ? "N0" : "N1";
        return value.ToString(format, System.Globalization.CultureInfo.GetCultureInfo("fr-FR"));
    }

    private static Dictionary<string, string> PeriodVariables(ReportNarrativeContextDto context) =>
        Variables(
            ("from", context.Metadata.From == default
                ? "non renseignée"
                : FormatReportDate(context.Metadata.From, context.Metadata.TimeZone)),
            ("to", context.Metadata.To == default
                ? "non renseignée"
                : FormatReportEndDate(context.Metadata.To, context.Metadata.TimeZone)));

    private static string FormatReportDate(DateTime value, string timeZoneName) =>
        ReportPeriodHelper.ConvertToLocalTime(value, timeZoneName)
            .ToString("dd MMMM yyyy", CultureInfo.GetCultureInfo("fr-FR"));

    private static string FormatReportEndDate(DateTime exclusiveEnd, string timeZoneName) =>
        exclusiveEnd == DateTime.MinValue
            ? "non renseignée"
            : FormatReportDate(exclusiveEnd.AddTicks(-1), timeZoneName);

    private static string FormatReportDateTime(DateTime value, string timeZoneName) =>
        $"{ReportPeriodHelper.ConvertToLocalTime(value, timeZoneName).ToString("dd MMMM yyyy 'à' HH:mm", CultureInfo.GetCultureInfo("fr-FR"))} ({timeZoneName})";

    private static string FormatPredictiveAsOf(ReportNarrativeContextDto context)
    {
        var referenceTime = context.PredictiveAsOf ?? context.Metadata.ReferenceTime;
        return referenceTime == default
            ? "non fournie"
            : FormatReportDateTime(referenceTime, context.Metadata.TimeZone);
    }

    private static string FormatWorkloadAggregate(string aggregate)
    {
        var separator = aggregate.IndexOf(": total=", StringComparison.OrdinalIgnoreCase);
        if (separator < 0)
            return aggregate;
        var agent = aggregate[..separator].Trim();
        var total = aggregate[(separator + 8)..].Trim();
        return $"{agent} ({total} tickets)";
    }

    private void AddKpi(
        ICollection<ReportNarrativeBlockDto> blocks,
        ReportNarrativeContextDto context,
        string section,
        string role,
        string templateId,
        string claim,
        ReportNarrativeKpiDto? kpi,
        ref int order,
        params (string Key, string Value)[] extra)
    {
        if (kpi is null || kpi.Value is null)
            return;
        var variables = Variables(("value", Value(kpi)));
        foreach (var item in extra)
            variables[item.Key] = item.Value;
        Add(blocks, context, section, role, templateId, claim, kpi.DataNature, variables, kpi.EvidenceIds, ref order, kpi.Status);
    }

    private void AddPredictive(
        ICollection<ReportNarrativeBlockDto> blocks,
        ReportNarrativeContextDto context,
        string section,
        string role,
        string templateId,
        string population,
        ref int order,
        string evidenceKpi = "PredictiveSlaRiskRate")
    {
        var asOf = FormatPredictiveAsOf(context);
        Add(blocks, context, section, role, templateId, "PredictiveClaim", "PREDICTED",
            Variables(("population", population), ("asOf", asOf)),
            EvidenceForKpi(context, evidenceKpi), ref order,
            SectionStatus(context, section));
    }

    private void Add(
        ICollection<ReportNarrativeBlockDto> blocks,
        ReportNarrativeContextDto context,
        string section,
        string role,
        string templateId,
        string claim,
        string nature,
        IReadOnlyDictionary<string, string> variables,
        IReadOnlyCollection<string> evidence,
        ref int order,
        string? status = null,
        string? semanticState = null)
    {
        var template = _templates.Get(templateId);
        var resolvedStatus = status ?? SectionStatus(context, section);
        if (resolvedStatus == "Available")
            resolvedStatus = "AVAILABLE";
        // BD policies are normative gates. They must not suppress descriptive
        // sections or demonstrated findings; only recommendations and actions
        // retain NOT_AUTHORIZED as a render state.
        if (resolvedStatus == "NOT_AUTHORIZED" && templateId != "GATED_ACTION_PLAN")
            resolvedStatus = evidence.Count > 0 ? "PARTIAL" : "NOT_AVAILABLE";
        var resolvedSemanticState = string.IsNullOrWhiteSpace(semanticState) ? resolvedStatus : semanticState;
        var plan = _paragraphPlanner.Plan(section, role, templateId, variables, evidence, nature, resolvedSemanticState);
        var allowed = _claims.IsAllowed(template, claim, resolvedStatus, nature, evidence);
        var rendered = allowed
            ? string.Join(" ", plan.OrderedClauses.Select(clausePlan =>
            {
                var clauseTemplate = _templates.Get(clausePlan.TemplateId);
                return _clauses.Compose(clauseTemplate, clausePlan.Variables, $"{plan.ParagraphId}:{clausePlan.ClauseFamily}");
            }).Where(text => !string.IsNullOrWhiteSpace(text)))
            : string.Empty;
        blocks.Add(new ReportNarrativeBlockDto
        {
            BlockId = $"{section}.{role.ToLowerInvariant()}.{order}",
            SectionId = section,
            Role = role,
            SemanticState = resolvedSemanticState,
            TemplateFamily = template.Family,
            TemplateId = template.TemplateId,
            Variables = variables.ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal),
            EvidenceReferences = evidence.ToList(),
            SourceFactIds = evidence.ToList(),
            DataNature = nature,
            ClaimType = claim,
            Status = allowed ? resolvedStatus : (resolvedStatus == "NOT_AUTHORIZED" ? resolvedStatus : "NOT_AVAILABLE"),
            Order = order++,
            RenderedText = rendered
        });
    }

    private static ReportNarrativeKpiDto? FindKpi(ReportNarrativeContextDto context, string key) =>
        context.Kpis.FirstOrDefault(kpi =>
            string.Equals(NormalizeKey(kpi.KpiId), NormalizeKey(key), StringComparison.Ordinal));

    private static string NormalizeKey(string value) =>
        new string(value.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    private static string ClaimForDataNature(string dataNature) =>
        dataNature.Trim().ToUpperInvariant() switch
        {
            "PREDICTED" => "PredictiveClaim",
            "DERIVED" => "DerivedClaim",
            _ => "FactualClaim"
        };

    private static string Value(ReportNarrativeKpiDto? kpi) =>
        kpi?.Value is double value && double.IsFinite(value) ? FormatNumber(value) : "—";

    private static string Value(int? value) =>
        value.HasValue ? FormatNumber(value.Value) : "—";

    private static Dictionary<string, string> Variables(params (string Key, string Value)[] values) =>
        values.ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal);

    private static string SectionStatus(ReportNarrativeContextDto context, string id)
    {
        var status = context.Sections.FirstOrDefault(section => section.SectionId == id)?.Status;
        if (id is "recommendations" or "findings-recommendations" &&
            context.Findings.Any(finding => finding.Status is "AVAILABLE" or "PARTIAL" or "PUBLISHED"))
        {
            return "AVAILABLE";
        }
        if (status is null && id == "current-sla-intelligence")
            status = context.Sections.FirstOrDefault(section => section.SectionId == "sla-intelligence")?.Status;
        if (status is null && id == "resolution-time")
            status = context.Sections.FirstOrDefault(section => section.SectionId == "performance")?.Status;
        if (status is null && id == "real-satisfaction-notes")
            status = context.Sections.FirstOrDefault(section => section.SectionId == "satisfaction-real")?.Status;
        if (status is null && id == "predicted-satisfaction")
            status = context.Sections.FirstOrDefault(section => section.SectionId == "satisfaction-predicted")?.Status;
        if (status is null && id == "methodology-limitations")
            status = context.Sections.FirstOrDefault(section => section.SectionId == "methodology")?.Status;
        return status ?? "NOT_AVAILABLE";
    }

    private static IReadOnlyCollection<string> EvidenceForSection(ReportNarrativeContextDto context, params string[] ids) =>
        context.Sections.Where(section => ids.Contains(section.SectionId, StringComparer.Ordinal))
            .SelectMany(section => section.EvidenceIds)
            .Concat(ids.Contains("methodology", StringComparer.Ordinal)
                ? context.Limitations.SelectMany(limitation => limitation.EvidenceIds)
                : [])
            .Distinct(StringComparer.Ordinal)
            .ToList();

    private static IReadOnlyCollection<string> EvidenceForTable(ReportNarrativeContextDto context, string tableId) =>
        context.Tables.FirstOrDefault(table => table.TableId == tableId)?.EvidenceIds ?? [];

    private static IReadOnlyCollection<string> EvidenceForKpi(ReportNarrativeContextDto context, string key) =>
        FindKpi(context, key)?.EvidenceIds ?? [];

}
