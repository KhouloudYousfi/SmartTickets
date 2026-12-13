using System.Globalization;
using SmartTickets.Core.DTOs.Report;

namespace SmartTickets.Infrastructure.Services;

public sealed class ReportNarrativeContextService
{
    public ReportNarrativeContextDto Build(ReportResponseDto report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var context = new ReportNarrativeContextDto
        {
            Metadata = report.Metadata,
            PredictiveAsOf = report.Scopes.PredictiveAsOf,
            PredictiveSlaPredictionsSucceeded = report.PredictiveSla.PredictionsSucceeded,
            PredictiveSatisfactionPredictionsSucceeded = report.PredictiveSatisfaction.PredictionsSucceeded,
            Insights = report.Insights.ToList(),
            Findings = report.Findings.ToList(),
            Alerts = report.Alerts.ToList(),
            Recommendations = report.Recommendations.ToList(),
            ActionPlan = report.ActionPlan.ToList(),
            Models = report.ModelMetrics,
            Topsis = report.Topsis
        };

        var manifest = ReportNarrativeContractManifest.FromReport(report);
        AddSections(context, report, manifest);
        AddPopulations(context, report);
        AddKpis(context, report);
        AddCharts(context, report, manifest);
        AddTables(context, report, manifest);
        AddLimitations(context, report);
        AddEvidence(context, report);
        context.ExecutiveSummary = BuildExecutiveSummary(context, report);
        return context;
    }

    private static ReportExecutiveSummaryContextDto BuildExecutiveSummary(
        ReportNarrativeContextDto context,
        ReportResponseDto report) =>
        new()
        {
            DataStatus = report.Kpis.TotalTickets == 0 ? "INSUFFICIENT_DATA" : "AVAILABLE",
            SourceId = "report.executive-summary",
            EvidenceIds = context.Evidence.Select(item => item.EvidenceId).Take(12).ToList(),
            KeyFactIds = context.Kpis.Select(item => item.KpiId)
                .Concat(context.Alerts.Select(item => item.Id))
                .Concat(context.Recommendations.Select(item => item.Id))
                .Distinct(StringComparer.Ordinal)
                .Take(20)
                .ToList(),
            Status = report.Kpis.TotalTickets == 0 ? "INSUFFICIENT_DATA" : "AVAILABLE",
            DataNature = "DERIVED"
        };

    private static void AddSections(
        ReportNarrativeContextDto context,
        ReportResponseDto report,
        ReportNarrativeContractManifest manifest)
    {
        var sections = new[]
        {
            ("executive-summary", "Synthèse exécutive", "Fournir le contexte factuel du Report sans générer de phrase."),
            ("activity", "Activité", "Décrire les volumes de tickets créés, actifs et clôturés."),
            ("performance", "Performance", "Expliquer la résolution et les tendances observées."),
            ("historical-sla", "SLA historique", "Présenter la conformité SLA réellement observée."),
            ("sla-intelligence", "Intelligence SLA", "Expliquer les signaux SlaRisk actuels."),
            ("satisfaction", "Satisfaction", "Distinguer notes enregistrées et prédictions actuelles."),
            ("satisfaction-real", "Satisfaction historique enregistrée", "Présenter les notes de satisfaction enregistrées."),
            ("satisfaction-predicted", "Satisfaction prédite", "Présenter les scores de satisfaction prédits actuels."),
            ("workload", "Charge", "Décrire la répartition observée par agent."),
            ("topsis", "TOPSIS", "Expliquer la priorisation actuelle et ses limites de périmètre."),
            ("insights", "Insights", "Relier les observations et signaux aux preuves disponibles."),
            ("alerts", "Alertes", "Présenter uniquement les alertes dont les conditions sont réunies."),
            ("recommendations", "Recommandations", "Présenter les observations analytiques validées et leurs éventuelles recommandations."),
            ("action-plan", "Plan de revue", "Présenter les étapes d'analyse utiles au responsable support."),
            ("methodology", "Méthodologie", "Décrire le périmètre, les règles d'analyse et les limites."),
            ("limitations", "Limitations", "Décrire les absences de données et les exclusions.")
        };

        foreach (var section in sections.Where(item => manifest.SectionIds.Contains(item.Item1)))
        {
            context.Sections.Add(new ReportNarrativeSectionDto
            {
                SectionId = section.Item1,
                SectionTitle = section.Item2,
                SectionPurpose = section.Item3
                ,SourceId = $"report.section.{section.Item1}"
                ,Status = GetSectionStatus(section.Item1, report)
            });
        }
    }

    private static string GetSectionStatus(string sectionId, ReportResponseDto report) =>
        sectionId switch
        {
            "findings-recommendations" or "recommendations" =>
                report.Findings.Any(finding => finding.Status is "AVAILABLE" or "PARTIAL" or "PUBLISHED") ||
                report.CanonicalRecommendations.Any(recommendation => recommendation.Status is "AVAILABLE" or "PARTIAL") ||
                report.Recommendations.Any(recommendation => recommendation.Status is "AVAILABLE" or "PARTIAL")
                    ? "AVAILABLE"
                    : report.Insights.Count > 0 ? "PARTIAL" : "NOT_AVAILABLE",
            "action-plan" =>
                report.CanonicalActionPlan.Any(item => item.Status is "AVAILABLE" or "PARTIAL") ||
                report.ActionPlan.Any(item => item.Status is "AVAILABLE" or "PARTIAL")
                    ? "AVAILABLE"
                    : report.CanonicalRecommendations.Count > 0 ||
                      report.Recommendations.Count > 0 ||
                      report.PolicyBlockedRecommendations.Count > 0
                        ? "PARTIAL"
                        : "NOT_AVAILABLE",
            "sla-intelligence" => GetPredictiveAvailabilityStatus(
                report.PredictiveSla.PopulationEligible,
                report.PredictiveSla.PredictionsSucceeded,
                report.PredictiveSla.PredictionsFailed),
            "satisfaction" => GetCombinedSatisfactionStatus(report),
            "satisfaction-real" => GetRealSatisfactionStatus(report.Satisfaction.Real),
            "satisfaction-predicted" => GetPredictiveAvailabilityStatus(
                report.PredictiveSatisfaction.PopulationEligible,
                report.PredictiveSatisfaction.PredictionsSucceeded,
                report.PredictiveSatisfaction.PredictionsFailed),
            "historical-sla" => GetHistoricalSlaStatus(report),
            "performance" => GetResolutionStatus(report.Resolution),
            "activity" or "workload" or "topsis" or
                "methodology" or "limitations" or "executive-summary" =>
                report.Kpis.TotalTickets == 0 ? "NOT_AVAILABLE" : "AVAILABLE",
            _ => "AVAILABLE"
        };

    private static string GetHistoricalSlaStatus(ReportResponseDto report)
    {
        var eligible = report.Sla.TotalEligibleTickets;
        var hasObservedCandidates = report.Resolution.ClosedCount > 0 ||
            report.Sla.MissingThresholdCount > 0 ||
            report.Sla.InvalidThresholdCount > 0 ||
            report.Sla.HistoricalTrends.Any(item => item.EligibleCount > 0);
        if (HasHistoricalSlaResultInconsistency(
                eligible,
                report.Sla.CompliantCount,
                report.Sla.BreachedCount,
                report.Sla.ComplianceRate))
        {
            return "INSUFFICIENT_DATA";
        }

        var summaryStatus = GetHistoricalSlaResultStatus(
            eligible,
            report.Sla.CompliantCount,
            report.Sla.BreachedCount,
            report.Sla.ComplianceRate);
        if (eligible <= 0)
            return hasObservedCandidates || summaryStatus == "INSUFFICIENT_DATA"
                ? "INSUFFICIENT_DATA"
                : "NOT_AVAILABLE";

        var monthlyStatuses = report.Sla.HistoricalTrends
            .Select(item => GetHistoricalSlaResultStatus(
                item.EligibleCount,
                item.CompliantCount,
                item.BreachedCount,
                item.ComplianceRate))
            .ToList();
        var hasUsableResults = summaryStatus is "AVAILABLE" or "PARTIAL" ||
            monthlyStatuses.Any(status => status is "AVAILABLE" or "PARTIAL");
        if (!hasUsableResults)
            return "INSUFFICIENT_DATA";

        var hasKnownExclusions = report.Sla.MissingThresholdCount > 0 ||
            report.Sla.InvalidThresholdCount > 0 ||
            summaryStatus == "PARTIAL" ||
            monthlyStatuses.Any(status => status != "AVAILABLE");
        return hasKnownExclusions ? "PARTIAL" : "AVAILABLE";
    }

    internal static string GetHistoricalSlaResultStatus(
        int eligible,
        int compliant,
        int breached,
        double? complianceRate)
    {
        if (HasHistoricalSlaResultInconsistency(eligible, compliant, breached, complianceRate))
            return "INSUFFICIENT_DATA";

        var resultCount = (long)compliant + breached;
        if (eligible == 0)
            return "NOT_AVAILABLE";
        if (resultCount <= 0 ||
            complianceRate is not double rate ||
            !double.IsFinite(rate))
        {
            return "INSUFFICIENT_DATA";
        }

        return resultCount < eligible ? "PARTIAL" : "AVAILABLE";
    }

    private static bool HasHistoricalSlaResultInconsistency(
        int eligible,
        int compliant,
        int breached,
        double? complianceRate)
    {
        if (eligible < 0 || compliant < 0 || breached < 0)
            return true;

        var resultCount = (long)compliant + breached;
        if (resultCount > eligible ||
            (eligible == 0 && (resultCount != 0 || complianceRate.HasValue)) ||
            (resultCount == 0 && complianceRate.HasValue))
        {
            return true;
        }

        if (resultCount == 0 || complianceRate is not double rate)
            return false;

        if (!double.IsFinite(rate) || rate < 0d || rate > 100d)
            return true;

        var expectedRate = (double)compliant / eligible * 100d;
        return rate != expectedRate;
    }

    private static bool HasHistoricalSlaCandidates(ReportResponseDto report) =>
        report.Sla.TotalEligibleTickets > 0 ||
        report.Resolution.ClosedCount > 0 ||
        report.Sla.MissingThresholdCount > 0 ||
        report.Sla.InvalidThresholdCount > 0 ||
        report.Sla.HistoricalTrends.Any(item => item.EligibleCount > 0);

    private static string GetHistoricalSlaChartStatus(ReportResponseDto report)
    {
        var statuses = report.Sla.HistoricalTrends
            .Select(item => GetHistoricalSlaResultStatus(
                item.EligibleCount,
                item.CompliantCount,
                item.BreachedCount,
                item.ComplianceRate))
            .ToList();
        var hasUsableResults = statuses.Any(status => status is "AVAILABLE" or "PARTIAL");
        if (!hasUsableResults)
            return HasHistoricalSlaCandidates(report) ? "INSUFFICIENT_DATA" : "NOT_AVAILABLE";

        var hasKnownExclusions = report.Sla.MissingThresholdCount > 0 ||
            report.Sla.InvalidThresholdCount > 0 ||
            statuses.Any(status => status != "AVAILABLE");
        return hasKnownExclusions ? "PARTIAL" : "AVAILABLE";
    }

    private static string GetPredictiveAvailabilityStatus(int eligible, int succeeded, int failed)
    {
        if (eligible <= 0)
            return "NOT_AVAILABLE";
        if (succeeded == eligible && failed == 0)
            return "AVAILABLE";
        if (succeeded == 0)
            return failed == eligible ? "FAILED" : "INSUFFICIENT_DATA";
        return "PARTIAL";
    }

    private static string GetRealSatisfactionStatus(ReportRealSatisfactionDto real)
    {
        if (real.Population <= 0)
            return real.NoteCount > 0 ? "INSUFFICIENT_DATA" : "NOT_AVAILABLE";
        if (real.NoteCount <= 0)
            return "INSUFFICIENT_DATA";
        if (real.NoteCount > real.Population ||
            real.Coverage is not double coverage ||
            !double.IsFinite(coverage) ||
            coverage <= 0d ||
            coverage > 100d)
        {
            return "INSUFFICIENT_DATA";
        }
        if (real.NoteCount == real.Population && coverage == 100d)
            return "AVAILABLE";
        return real.NoteCount < real.Population && coverage < 100d
            ? "PARTIAL"
            : "INSUFFICIENT_DATA";
    }

    private static string GetRealSatisfactionNoteCountStatus(ReportRealSatisfactionDto real)
    {
        if (real.Population <= 0)
            return real.NoteCount > 0 ? "INSUFFICIENT_DATA" : "NOT_AVAILABLE";
        if (real.NoteCount < 0 || real.NoteCount > real.Population)
            return "INSUFFICIENT_DATA";
        return real.NoteCount == 0 ? "INSUFFICIENT_DATA" : "AVAILABLE";
    }

    private static string GetResolutionStatus(ReportResolutionDto resolution)
    {
        if (resolution.ClosedCount <= 0)
            return "NOT_AVAILABLE";
        if (resolution.ValidDurationCount <= 0)
            return "INSUFFICIENT_DATA";
        if (resolution.ValidDurationCount > resolution.ClosedCount)
            return "INSUFFICIENT_DATA";
        return resolution.ValidDurationCount < resolution.ClosedCount
            ? "PARTIAL"
            : "AVAILABLE";
    }

    private static string GetResolutionMetricStatus(ReportResolutionDto resolution, double? value)
    {
        var status = GetResolutionStatus(resolution);
        return value is null && status is "AVAILABLE" or "PARTIAL"
            ? "INSUFFICIENT_DATA"
            : status;
    }

    private static string GetCombinedSatisfactionStatus(ReportResponseDto report)
    {
        var statuses = new[]
        {
            GetRealSatisfactionStatus(report.Satisfaction.Real),
            GetPredictiveAvailabilityStatus(
                report.PredictiveSatisfaction.PopulationEligible,
                report.PredictiveSatisfaction.PredictionsSucceeded,
                report.PredictiveSatisfaction.PredictionsFailed)
        };
        if (statuses.All(status => status == "NOT_AVAILABLE"))
            return "NOT_AVAILABLE";
        if (statuses.Any(status => status == "FAILED"))
            return statuses.Any(status => status is "AVAILABLE" or "PARTIAL")
                ? "PARTIAL"
                : "FAILED";
        if (statuses.All(status => status == "AVAILABLE"))
            return "AVAILABLE";
        if (statuses.Any(status => status is "AVAILABLE" or "PARTIAL"))
            return "PARTIAL";
        return statuses.Contains("INSUFFICIENT_DATA") ? "INSUFFICIENT_DATA" : "NOT_AVAILABLE";
    }

    private static void AddPopulations(
        ReportNarrativeContextDto context,
        ReportResponseDto report)
    {
        context.Populations.Add(new ReportNarrativePopulationDto
        {
            PopulationType = report.Scopes.AnalyticsScope,
            PopulationCount = report.Kpis.TotalTickets,
            EligibleCount = report.Kpis.TotalTickets,
            DataNature = "OBSERVED"
        });
        context.Populations.Add(new ReportNarrativePopulationDto
        {
            PopulationType = report.Scopes.PredictiveScope,
            PopulationCount = report.PredictiveSla.PopulationTotal,
            EligibleCount = report.PredictiveSla.PopulationEligible,
            ExcludedCount = Math.Max(0, report.PredictiveSla.PopulationTotal - report.PredictiveSla.PopulationEligible),
            OutOfDomainCount = report.PredictiveSla.OutOfDomainCount,
            Coverage = report.PredictiveSla.Coverage,
            Failures = report.PredictiveSla.PredictionsFailed,
            DataNature = "DERIVED"
        });
        context.Populations.Add(new ReportNarrativePopulationDto
        {
            PopulationType = report.Scopes.SatisfactionPredictiveScope,
            PopulationCount = report.PredictiveSatisfaction.PopulationTotal,
            EligibleCount = report.PredictiveSatisfaction.PopulationEligible,
            ExcludedCount = Math.Max(0, report.PredictiveSatisfaction.PopulationTotal - report.PredictiveSatisfaction.PopulationEligible),
            Failures = report.PredictiveSatisfaction.PredictionsFailed,
            Coverage = report.PredictiveSatisfaction.Coverage,
            DataNature = "DERIVED"
        });
        context.Populations.Add(new ReportNarrativePopulationDto
        {
            PopulationType = "CURRENT_TOPSIS_POPULATION",
            PopulationCount = report.Topsis.TotalPopulation,
            EligibleCount = report.Topsis.EligibleForRanking,
            ExcludedCount = report.Topsis.ExcludedCount,
            DataNature = "DERIVED"
        });
    }

    private static void AddKpis(
        ReportNarrativeContextDto context,
        ReportResponseDto report)
    {
        foreach (var kpi in report.Kpis.Items)
        {
            context.Kpis.Add(new ReportNarrativeKpiDto
            {
                KpiId = kpi.Key,
                Label = kpi.Label,
                Value = kpi.Value,
                Numerator = kpi.Numerator,
                PopulationCount = kpi.PopulationCount,
                Unit = kpi.Unit,
                Period = FormatPeriodRange(report.Metadata),
                DataNature = GetKpiDataNature(kpi.Key),
                PreviousValue = kpi.PreviousValue,
                Status = kpi.Key == "AverageRealCustomerSatisfaction"
                    ? GetRealSatisfactionStatus(report.Satisfaction.Real)
                    : kpi.Key == "RatedTickets"
                        ? GetRealSatisfactionNoteCountStatus(report.Satisfaction.Real)
                    : kpi.Key is "AverageResolutionTime" or "MedianResolutionTime" or "P90ResolutionTime"
                        ? GetResolutionMetricStatus(report.Resolution, kpi.Value)
                        : NormalizeStatus(kpi.DataQualityStatus),
                Source = "Kpis.Items"
                ,SourceId = $"report.kpi.{kpi.Key}"
                ,EvidenceIds = new List<string> { $"evidence.kpi.{kpi.Key}" }
                ,InterpretationHint = "Décrire la valeur et sa comparaison sans inférer de causalité."
                ,AllowedClaims = new List<string> { "Décrire la valeur observée et sa variation." }
                ,ForbiddenClaims = new List<string> { "Affirmer une cause non présente dans les données." }
                ,Change = kpi.AbsoluteChange
            });
        }

        context.Kpis.Add(new ReportNarrativeKpiDto
        {
            KpiId = "predictive-sla-risk-rate",
            Label = "Taux de risque SLA actuel",
            Value = report.PredictiveSla.RiskRate,
            Unit = "%",
            Period = report.PredictiveSla.PredictiveAsOf?.ToString("O", CultureInfo.InvariantCulture) ?? "unavailable",
            DataNature = "PREDICTED",
            Status = GetPredictiveAvailabilityStatus(
                report.PredictiveSla.PopulationEligible,
                report.PredictiveSla.PredictionsSucceeded,
                report.PredictiveSla.PredictionsFailed),
            Source = "PredictiveSla.RiskRate"
            ,SourceId = "report.kpi.predictive-sla-risk-rate"
            ,EvidenceIds = new List<string> { "evidence.kpi.predictive-sla-risk-rate" }
            ,InterpretationHint = "Décrire un signal prédictif actuel, pas un fait historique."
            ,AllowedClaims = new List<string> { "Décrire le taux calculé sur les prédictions disponibles." }
            ,ForbiddenClaims = new List<string> { "Présenter le signal comme une observation historique." }
        });
        context.Kpis.Add(new ReportNarrativeKpiDto
        {
            KpiId = "real-satisfaction-average",
            Label = "Moyenne des notes historiques enregistrées",
            Value = report.Satisfaction.Real.Average,
            Unit = "note",
            Period = FormatPeriodRange(report.Metadata),
            DataNature = "DERIVED",
            Status = GetRealSatisfactionStatus(report.Satisfaction.Real),
            Source = "Satisfaction.Real.Average"
            ,SourceId = "report.kpi.real-satisfaction-average"
            ,EvidenceIds = new List<string> { "evidence.kpi.real-satisfaction-average" }
            ,InterpretationHint = "Décrire la moyenne des notes enregistrées."
            ,AllowedClaims = new List<string> { "Décrire les notes historiques enregistrées." }
            ,ForbiddenClaims = new List<string> { "Présenter cette valeur comme une prédiction." }
        });
        context.Kpis.Add(new ReportNarrativeKpiDto
        {
            KpiId = "real-satisfaction-population",
            Label = "Tickets clôturés éligibles à l'analyse de satisfaction",
            Value = report.Satisfaction.Real.Population,
            Unit = "tickets",
            Period = FormatPeriodRange(report.Metadata),
            DataNature = "OBSERVED",
            Status = report.Satisfaction.Real.Population == 0 ? "NOT_AVAILABLE" : "AVAILABLE",
            Source = "Satisfaction.Real.Population",
            SourceId = "report.kpi.real-satisfaction-population",
            EvidenceIds = new List<string> { "evidence.kpi.real-satisfaction-population" }
        });
        context.Kpis.Add(new ReportNarrativeKpiDto
        {
            KpiId = "valid-resolution-count",
            Label = "Tickets clôturés avec une durée de résolution positive valide",
            Value = report.Resolution.ValidDurationCount,
            Unit = "tickets",
            Period = FormatPeriodRange(report.Metadata),
            DataNature = "OBSERVED",
            Status = GetResolutionStatus(report.Resolution),
            Source = "Resolution.ValidDurationCount",
            SourceId = "report.kpi.valid-resolution-count",
            EvidenceIds = new List<string> { "evidence.kpi.valid-resolution-count" }
        });
        context.Kpis.Add(new ReportNarrativeKpiDto
        {
            KpiId = "historical-sla-compliance-rate",
            Label = "Conformité SLA historique",
            Value = report.Sla.ComplianceRate,
            Unit = "%",
            Period = FormatPeriodRange(report.Metadata),
            DataNature = "DERIVED",
            Status = GetHistoricalSlaStatus(report),
            Source = "Sla.ComplianceRate",
            SourceId = "report.kpi.historical-sla-compliance-rate",
            EvidenceIds = new List<string> { "evidence.kpi.historical-sla-compliance-rate" }
        });
        context.Kpis.Add(new ReportNarrativeKpiDto
        {
            KpiId = "historical-sla-eligible",
            Label = "Population SLA historique éligible",
            Value = report.Sla.TotalEligibleTickets,
            Unit = "tickets",
            Period = FormatPeriodRange(report.Metadata),
            DataNature = "OBSERVED",
            Status = report.Sla.TotalEligibleTickets == 0 ? "NOT_AVAILABLE" : "AVAILABLE",
            Source = "Sla.TotalEligibleTickets",
            SourceId = "report.kpi.historical-sla-eligible",
            EvidenceIds = new List<string> { "evidence.kpi.historical-sla-eligible" }
        });
        context.Kpis.Add(new ReportNarrativeKpiDto
        {
            KpiId = "historical-sla-compliant",
            Label = "Tickets conformes SLA historique",
            Value = report.Sla.CompliantCount,
            Unit = "tickets",
            Period = FormatPeriodRange(report.Metadata),
            DataNature = "OBSERVED",
            Status = report.Sla.TotalEligibleTickets == 0 ? "NOT_AVAILABLE" : "AVAILABLE",
            Source = "Sla.CompliantCount",
            SourceId = "report.kpi.historical-sla-compliant",
            EvidenceIds = new List<string> { "evidence.kpi.historical-sla-compliant" }
        });
        context.Kpis.Add(new ReportNarrativeKpiDto
        {
            KpiId = "historical-sla-breached",
            Label = "Dépassements SLA historiques",
            Value = report.Sla.BreachedCount,
            Unit = "tickets",
            Period = FormatPeriodRange(report.Metadata),
            DataNature = "OBSERVED",
            Status = report.Sla.TotalEligibleTickets == 0 ? "NOT_AVAILABLE" : "AVAILABLE",
            Source = "Sla.BreachedCount",
            SourceId = "report.kpi.historical-sla-breached",
            EvidenceIds = new List<string> { "evidence.kpi.historical-sla-breached" }
        });
        context.Kpis.Add(new ReportNarrativeKpiDto
        {
            KpiId = "predicted-satisfaction-average",
            Label = "Score de satisfaction prédit moyen",
            Value = report.PredictiveSatisfaction.AveragePredictedScore,
            Unit = "score",
            Period = report.PredictiveSatisfaction.PredictiveAsOf?.ToString("O", CultureInfo.InvariantCulture) ?? "unavailable",
            DataNature = "PREDICTED",
            Status = GetPredictiveAvailabilityStatus(
                report.PredictiveSatisfaction.PopulationEligible,
                report.PredictiveSatisfaction.PredictionsSucceeded,
                report.PredictiveSatisfaction.PredictionsFailed),
            Source = "PredictiveSatisfaction.Average",
            SourceId = "report.kpi.predicted-satisfaction-average",
            EvidenceIds = new List<string> { "evidence.kpi.predicted-satisfaction-average" }
        });
        var predictiveSlaStatus = GetPredictiveAvailabilityStatus(
            report.PredictiveSla.PopulationEligible,
            report.PredictiveSla.PredictionsSucceeded,
            report.PredictiveSla.PredictionsFailed);
        AddPredictiveKpi(context, "predictive-sla-eligible", "Tickets éligibles à la prédiction SLA", report.PredictiveSla.PopulationEligible, "tickets", "PredictiveSla.PopulationEligible");
        AddPredictiveKpi(context, "predictive-sla-succeeded", "Prédictions SLA réussies", report.PredictiveSla.PredictionsSucceeded, "tickets", "PredictiveSla.PredictionsSucceeded", predictiveSlaStatus);
        AddPredictiveKpi(context, "predictive-sla-high-critical", "Verdicts binaires SLA positifs", report.PredictiveSla.RiskCount, "tickets", "PredictiveSla.RiskCount", predictiveSlaStatus);
        AddPredictiveKpi(context, "predictive-sla-critical-risk", "Verdicts positifs classés dans la bande Critique", report.PredictiveSla.CriticalRiskCount, "tickets", "PredictiveSla.CriticalRiskCount", predictiveSlaStatus);
        AddPredictiveKpi(context, "predictive-sla-critical", "Prédictions classées dans la bande Critique", report.PredictiveSla.CriticalCount, "tickets", "PredictiveSla.CriticalCount", predictiveSlaStatus);
        AddPredictiveKpi(context, "predictive-sla-high", "Prédictions classées dans la bande Élevé", report.PredictiveSla.RiskDistribution.GetValueOrDefault("Eleve"), "tickets", "PredictiveSla.RiskDistribution.Eleve", predictiveSlaStatus);
        AddPredictiveKpi(context, "predictive-sla-coverage", "Couverture de la prédiction SLA", report.PredictiveSla.Coverage, "%", "PredictiveSla.Coverage", predictiveSlaStatus);
        AddPredictiveKpi(context, "predictive-sla-failures", "Échecs de prédiction SLA", report.PredictiveSla.PredictionsFailed, "tickets", "PredictiveSla.PredictionsFailed", predictiveSlaStatus);
    }

    private static void AddPredictiveKpi(
        ReportNarrativeContextDto context,
        string key,
        string label,
        double? value,
        string unit,
        string source,
        string? status = null)
    {
        context.Kpis.Add(new ReportNarrativeKpiDto
        {
            KpiId = key,
            Label = label,
            Value = value,
            Unit = unit,
            Period = context.PredictiveAsOf?.ToString("O", CultureInfo.InvariantCulture) ?? "unavailable",
            DataNature = "PREDICTED",
            Status = status ?? (value is null ? "NOT_AVAILABLE" : "AVAILABLE"),
            Source = source,
            SourceId = $"report.kpi.{key}",
            EvidenceIds = new List<string> { $"evidence.kpi.{key}" }
        });
    }

    private static string GetKpiDataNature(string key) =>
        key switch
        {
            "ClosureRate" or
            "AverageResolutionTime" or
            "MedianResolutionTime" or
            "AverageRealCustomerSatisfaction" => "DERIVED",
            _ => "OBSERVED"
        };

    private static void AddCharts(
        ReportNarrativeContextDto context,
        ReportResponseDto report,
        ReportNarrativeContractManifest manifest)
    {
        if (manifest.ChartIds.Contains("activity-trends"))
        {
            var trend = new ReportNarrativeChartDto
            {
                ChartId = "activity-trends",
                Title = "Activité mensuelle",
                Purpose = "Les créations sont regroupées par DateCreation; les clôtures par DateFermeture au sein de la cohorte filtrée. Ces flux d'événements distincts ne mesurent ni un stock ni une croissance de backlog.",
                Metric = "CreatedCount/ClosedCount",
                Unit = "tickets",
                DataNature = "OBSERVED",
                Population = "FILTERED_CREATION_COHORT_EVENT_FLOWS",
                Period = FormatPeriodRange(report.Metadata),
                SourceId = "report.chart.activity-trends",
                EvidenceIds = new List<string> { "evidence.chart.activity-trends" }
            };
            trend.KeyFindings.AddRange(GetPartialMonthFindings(
                report.Metadata,
                report.Trends.Periods.Select(item => item.Period)));
            trend.KeyFindings.Add(
                $"Créations par DateCreation et clôtures par DateFermeture pour la cohorte de création filtrée, période {FormatPeriodInterval(report.Metadata)}; un écart entre ces flux n'est pas une mesure de stock ou de backlog.");
            foreach (var period in report.Trends.Periods)
            {
                trend.DataPoints.Add(new ReportNarrativeDataPointDto
                {
                    Label = $"{period.Period}:created",
                    Value = period.CreatedCount
                });
                trend.DataPoints.Add(new ReportNarrativeDataPointDto
                {
                    Label = $"{period.Period}:closed",
                    Value = period.ClosedCount
                });
            }
            context.Charts.Add(trend);
        }

        var categoryFindings = BuildCategoryDistributionFindings(report);
        var categoryTotal = report.Contributions.Sum(item => item.Count);
        var categoryPopulationMatches = categoryTotal == report.Kpis.TotalTickets;
        AddNumericChart(context, manifest, "category-distribution", "Répartition par catégorie",
            "Présenter descriptivement les volumes par catégorie, leur part de la population filtrée et la comparaison avec la catégorie suivante; aucun lien causal ou problème n'est déduit.", "TicketCount", "tickets",
            categoryPopulationMatches
                ? report.Contributions
                    .Select(item => (item.Category, (double)item.Count))
                    .ToList()
                : new List<(string Label, double Value)>(),
            "OBSERVED", report.Scopes.AnalyticsScope,
            FormatPeriodRange(report.Metadata),
            categoryFindings);
        if (manifest.ChartIds.Contains("sla-risk-distribution"))
            context.Charts.Add(new ReportNarrativeChartDto
            {
                ChartId = "sla-risk-distribution",
                Title = "Distribution du risque SLA prédit",
                Purpose = "Répartition des niveaux de risque prédits parmi les prédictions SLA réussies; ce graphique ne représente pas les dépassements SLA historiques.",
                Metric = "RiskDistribution",
                Unit = "tickets",
                DataNature = "PREDICTED",
                Population = report.Scopes.PredictiveScope,
                Period = report.PredictiveSla.PredictiveAsOf?.ToString("O", CultureInfo.InvariantCulture) ?? "unavailable",
                SourceId = "report.chart.sla-risk-distribution",
                EvidenceIds = new List<string> { "evidence.chart.sla-risk-distribution" },
                KeyFindings = GetPredictiveCoverageFindings(
                    "SLA",
                    report.PredictiveSla.PopulationEligible,
                    report.PredictiveSla.PredictionsSucceeded,
                    report.PredictiveSla.PredictionsFailed,
                    report.PredictiveSla.Coverage,
                    report.PredictiveSla.PredictiveAsOf,
                    report.PredictiveSla),
                Status = GetChartStatus(
                    report.PredictiveSla.RiskDistribution.Count(item => item.Value > 0),
                    GetPredictiveAvailabilityStatus(
                        report.PredictiveSla.PopulationEligible,
                        report.PredictiveSla.PredictionsSucceeded,
                        report.PredictiveSla.PredictionsFailed)),
                DataPoints = report.PredictiveSla.RiskDistribution
                    .Where(item => item.Value > 0)
                    .Select(item => new ReportNarrativeDataPointDto { Label = item.Key, Value = item.Value })
                    .ToList()
            });

        AddNumericChart(context, manifest, "resolution-trends", "Tendance de résolution observée",
            "Comparer les durées moyennes et médianes valides par mois de clôture.", "ResolutionMinutes", "minutes",
            report.Performance.ResolutionTrends
                .SelectMany(item => new[]
                {
                    (Label: $"{item.Period}:average", Value: item.AverageResolutionMinutes),
                    (Label: $"{item.Period}:median", Value: item.MedianResolutionMinutes)
                })
                .Where(item => item.Value.HasValue)
                .Select(item => (item.Label, item.Value!.Value))
                .ToList(),
            "DERIVED", "VALID_RESOLUTION_POPULATION", FormatPeriodRange(report.Metadata),
            GetPartialMonthFindings(report.Metadata, report.Performance.ResolutionTrends.Select(item => item.Period))
                .Concat(report.Performance.ResolutionTrends.Select(item =>
                    $"Pour {item.Period}, les séries moyenne et médiane reposent sur {item.TicketCount} tickets clôturés avec une durée positive valide."))
                .Concat(new[]
                {
                    report.Resolution.P90Minutes.HasValue
                        ? $"P90 global de la population de résolution de la période : {FormatNumber(report.Resolution.P90Minutes.Value)} minutes sur {report.Resolution.ValidDurationCount} durées valides."
                        : $"P90 global non disponible; la population de résolution comprend {report.Resolution.ValidDurationCount} durées valides."
                })
                .ToList(),
            GetResolutionStatus(report.Resolution));
        var historicalSlaFindings = GetPartialMonthFindings(
                report.Metadata,
                report.Sla.HistoricalTrends.Select(item => item.Period))
            .Concat(new[]
            {
                $"Cohorte des tickets créés dans {FormatPeriodInterval(report.Metadata)}; chaque période est le mois local de DateFermeture ({report.Metadata.TimeZone}). Le seuil est la valeur actuellement configurée sur le client."
            })
            .Concat(report.Sla.HistoricalTrends.Select(item =>
                $"Pour {item.Period}, N éligible={item.EligibleCount}, conformes={item.CompliantCount}, dépassements={item.BreachedCount}; conformité={FormatPercent(item.ComplianceRate)} avec ce même N. Les taux décrivent des cohortes/expositions variables et ne prouvent pas une amélioration opérationnelle."));
        AddNumericChart(context, manifest, "historical-sla-trends", "Conformité SLA historique",
            "Présenter la conformité SLA observée par mois local de clôture, pour les tickets de la cohorte de création filtrée. Les variations de taux ne démontrent pas à elles seules une amélioration opérationnelle.", "ComplianceRate", "%", report.Sla.HistoricalTrends
                .Where(item => GetHistoricalSlaResultStatus(
                    item.EligibleCount,
                    item.CompliantCount,
                    item.BreachedCount,
                    item.ComplianceRate) is "AVAILABLE" or "PARTIAL")
                .Select(item => (item.Period, item.ComplianceRate!.Value)).ToList(),
            "DERIVED", "HISTORICAL_SLA_ELIGIBLE_POPULATION", FormatPeriodRange(report.Metadata),
            historicalSlaFindings.ToList(),
            GetHistoricalSlaChartStatus(report));
        AddNumericChart(context, manifest, "sla-risk-probability-buckets", "Buckets de probabilité SLA",
            "Distribution descriptive des scores de probabilité SLA prédits parmi les prédictions réussies; ces buckets ne mesurent ni la précision ni la calibration.", "ProbabilityBucket", "tickets", report.PredictiveSla.ProbabilityBuckets
                .Where(item => item.Count > 0)
                .Select(item => (item.Label, (double)item.Count)).ToList(),
            "PREDICTED", report.Scopes.PredictiveScope,
            report.PredictiveSla.PredictiveAsOf?.ToString("O", CultureInfo.InvariantCulture) ?? "unavailable",
            GetPredictiveCoverageFindings(
                "SLA",
                report.PredictiveSla.PopulationEligible,
                report.PredictiveSla.PredictionsSucceeded,
                report.PredictiveSla.PredictionsFailed,
                report.PredictiveSla.Coverage,
                report.PredictiveSla.PredictiveAsOf)
                .Append("Les fréquences par intervalle décrivent uniquement les scores prédits; aucun résultat observé apparié n'est utilisé pour une affirmation de calibration ou d'exactitude.")
                .ToList(),
            GetPredictiveAvailabilityStatus(
                report.PredictiveSla.PopulationEligible,
                report.PredictiveSla.PredictionsSucceeded,
                report.PredictiveSla.PredictionsFailed));
        var priorityDenominators = report.PredictiveSla.PriorityHeatmap
            .GroupBy(item => item.Priority)
            .ToDictionary(group => group.Key, group => group.Sum(item => item.Count));
        var priorityPoints = report.PredictiveSla.PriorityHeatmap
            .Select(item => (
                Label: $"{item.RiskLevel}:{item.Priority}",
                Value: Percentage(item.Count, priorityDenominators[item.Priority])))
            .Where(item => item.Value.HasValue)
            .Select(item => (item.Label, item.Value!.Value))
            .ToList();
        AddNumericChart(context, manifest, "sla-risk-priority-heatmap", "Risque SLA par priorité",
            "Présenter les parts des niveaux de risque prédits au sein de chaque priorité; les couleurs représentent des taux conditionnels à la priorité, pas des volumes bruts.", "WithinPriorityRiskRate", "%", priorityPoints,
            "PREDICTED", report.Scopes.PredictiveScope,
            report.PredictiveSla.PredictiveAsOf?.ToString("O", CultureInfo.InvariantCulture) ?? "unavailable",
            BuildPriorityHeatmapFindings(report.PredictiveSla.PriorityHeatmap),
            GetPredictiveAvailabilityStatus(
                report.PredictiveSla.PopulationEligible,
                report.PredictiveSla.PredictionsSucceeded,
                report.PredictiveSla.PredictionsFailed));
        AddNumericChart(context, manifest, "satisfaction-real-distribution", "Distribution des notes historiques enregistrées",
            "Présenter uniquement les notes 1 à 5 enregistrées dans Ticket.Note; les répondants ne représentent pas nécessairement tous les tickets clôturés.", "RecordedHistoricalRating", "tickets", report.Satisfaction.Real.Distribution
                .Select(item => (item.Note.ToString(CultureInfo.InvariantCulture), (double)item.Count)).ToList(),
            "OBSERVED", "RECORDED_CLOSED_TICKET_NOTES",
            FormatPeriodRange(report.Metadata),
            BuildRealSatisfactionFindings(report.Satisfaction.Real),
            GetRealSatisfactionStatus(report.Satisfaction.Real));
        AddNumericChart(context, manifest, "satisfaction-current-distribution", "Distribution de satisfaction prédite",
            "Présenter des scores de satisfaction prédits, distincts des notes clients enregistrées; cette population est indépendante de l'éligibilité SLA.", "PredictedRating", "tickets", report.PredictiveSatisfaction.Distribution
                .Where(item => item.Value > 0)
                .Select(item => (item.Key, (double)item.Value)).ToList(),
            "PREDICTED", report.Scopes.SatisfactionPredictiveScope,
            report.PredictiveSatisfaction.PredictiveAsOf?.ToString("O", CultureInfo.InvariantCulture) ?? "unavailable",
            GetPredictiveCoverageFindings(
                "Satisfaction",
                report.PredictiveSatisfaction.PopulationEligible,
                report.PredictiveSatisfaction.PredictionsSucceeded,
                report.PredictiveSatisfaction.PredictionsFailed,
                report.PredictiveSatisfaction.Coverage,
                report.PredictiveSatisfaction.PredictiveAsOf)
                .Append("Ces valeurs sont des prédictions, jamais des notes ou retours clients enregistrés.")
                .ToList(),
            GetPredictiveAvailabilityStatus(
                report.PredictiveSatisfaction.PopulationEligible,
                report.PredictiveSatisfaction.PredictionsSucceeded,
                report.PredictiveSatisfaction.PredictionsFailed));
        AddNumericChart(context, manifest, "sla-risk-by-category", "Taux de risque SLA prédit par catégorie",
            "Comparer les taux au sein de chaque catégorie, calculés sur les prédictions SLA réussies; les comptes et dénominateurs sont fournis comme contexte, sans interprétation causale.", "RiskRate", "%", report.PredictiveSla.ByCategory
                .Where(item => item.PredictedCount > 0 && item.RiskRate.HasValue)
                .Select(item => (item.CategoryLabel ?? "unknown", item.RiskRate!.Value)).ToList(),
            "PREDICTED", report.Scopes.PredictiveScope,
            report.PredictiveSla.PredictiveAsOf?.ToString("O", CultureInfo.InvariantCulture) ?? "unavailable",
            BuildSlaRiskGroupFindings(report.PredictiveSla.ByCategory, byCategory: true),
            GetPredictiveAvailabilityStatus(
                report.PredictiveSla.PopulationEligible,
                report.PredictiveSla.PredictionsSucceeded,
                report.PredictiveSla.PredictionsFailed));
        AddNumericChart(context, manifest, "sla-risk-by-agent", "Taux de risque SLA prédit par agent",
            "Présenter des taux descriptifs par agent, avec leurs dénominateurs; ces valeurs ne mesurent ni la performance individuelle, ni la responsabilité, ni la charge.", "RiskRate", "%", report.PredictiveSla.ByAgent
                .Where(item => item.PredictedCount > 0 && item.RiskRate.HasValue)
                .OrderBy(item => item.AgentLabel, StringComparer.Ordinal)
                .Select(item => (item.AgentLabel, item.RiskRate!.Value)).ToList(),
            "PREDICTED", report.Scopes.PredictiveScope,
            report.PredictiveSla.PredictiveAsOf?.ToString("O", CultureInfo.InvariantCulture) ?? "unavailable",
            BuildSlaRiskGroupFindings(report.PredictiveSla.ByAgent, byCategory: false),
            GetPredictiveAvailabilityStatus(
                report.PredictiveSla.PopulationEligible,
                report.PredictiveSla.PredictionsSucceeded,
                report.PredictiveSla.PredictionsFailed));
        var workloadAgents = report.Workload.Agents
                .OrderByDescending(item => item.ClosedTickets)
                .ThenBy(item => item.Label, StringComparer.Ordinal)
                .Take(10)
                .ToList();
        var workloadFindings = new List<string>
        {
            $"Tickets actifs du périmètre filtré à la référence du rapport : {report.Workload.Agents.Sum(item => item.ActiveTickets)}; le graphique affiche au plus dix groupes triés par nombre actif.",
            $"Tickets clôturés dans la cohorte de création filtrée : {report.Workload.Agents.Sum(item => item.ClosedTickets)}; ils sont présentés séparément et ne sont pas ajoutés aux actifs."
        };
        if (report.Workload.Agents.Count == 0)
            workloadFindings.Add("Aucun groupe d'affectation n'est disponible pour les volumes actifs ou clôturés.");
        AddNumericChart(context, manifest, "workload-by-agent", "Répartition des tickets clôturés par agent",
            "Les tickets actifs et les clôtures de la cohorte sont deux séries distinctes; les clôtures sont un volume historique, pas une mesure de charge active.", "ActiveAndClosedTickets", "tickets",
            workloadAgents
                .SelectMany(item => new[]
                {
                    (Label: $"{item.Label}:active", Value: (double)item.ActiveTickets),
                    (Label: $"{item.Label}:closed-cohort", Value: (double)item.ClosedTickets)
                })
                .ToList(),
            "OBSERVED", "WORKLOAD_ACTIVE_AND_CLOSED_COHORT_SEPARATE",
            FormatPeriodRange(report.Metadata),
            workloadFindings);
    }

    private static List<string> BuildCategoryDistributionFindings(ReportResponseDto report)
    {
        var categories = report.Contributions
            .OrderByDescending(item => item.Count)
            .ThenBy(item => item.Category, StringComparer.Ordinal)
            .ToList();
        var totalCount = categories.Sum(item => item.Count);
        var population = report.Kpis.TotalTickets;
        var findings = new List<string>
        {
            $"Période de création filtrée : {FormatPeriodInterval(report.Metadata)}; population totale N={population}; somme des comptes de catégorie={totalCount}."
        };
        if (totalCount != population)
        {
            var rawCounts = string.Join(
                ", ",
                categories.Select(item => $"{item.Category}={item.Count}"));
            findings.Add($"Comptes descriptifs non réconciliés : {rawCounts}; aucune part ni comparaison de dominance n'est interprétée.");
            return findings;
        }
        if (categories.Count == 0 || population == 0)
        {
            findings.Add("Aucune catégorie n'est représentée dans la population filtrée.");
            return findings;
        }

        var top = categories[0];
        findings.Add(
            $"Catégorie la plus fréquente : {top.Category}, {top.Count}/{population} tickets ({FormatPercent(Percentage(top.Count, population))}); cette fréquence n'établit ni problème ni cause.");
        if (categories.Count > 1)
        {
            var runnerUp = categories[1];
            findings.Add(
                $"Catégorie suivante : {runnerUp.Category}, {runnerUp.Count}/{population} tickets ({FormatPercent(Percentage(runnerUp.Count, population))}).");
        }
        return findings;
    }

    private static List<string> GetPredictiveCoverageFindings(
        string predictionKind,
        int eligible,
        int succeeded,
        int failed,
        double? coverage,
        DateTime? asOf,
        ReportPredictiveSlaDto? slaExclusions = null)
    {
        var findings = new List<string>
        {
            $"Dénominateur de la distribution {predictionKind} : N={succeeded} prédictions réussies.",
            $"Entonnoir {predictionKind} : éligibles={eligible}, succès={succeeded}, échecs={failed}, couverture={FormatPercent(coverage)}.",
            $"Prédiction en date de : {asOf?.ToString("O", CultureInfo.InvariantCulture) ?? "non disponible"}."
        };

        if (slaExclusions is not null)
            findings.AddRange(GetSlaExclusionFindings(slaExclusions));

        return findings;
    }

    private static List<string> GetSlaExclusionFindings(ReportPredictiveSlaDto sla)
    {
        if (sla.PopulationTotal < 0 ||
            sla.PopulationEligible < 0 ||
            sla.PopulationEligible > sla.PopulationTotal)
        {
            return new List<string>
            {
                $"Exclusions SLA : total={sla.PopulationTotal}, éligibles={sla.PopulationEligible}; le nombre de tickets exclus n'est pas déterminable car les populations ne se réconcilient pas."
            };
        }

        var reasons = new List<string>();
        if (sla.MissingThresholdCount > 0)
            reasons.Add($"seuil SLA absent={sla.MissingThresholdCount}");
        if (sla.ZeroThresholdCount > 0)
            reasons.Add($"seuil SLA nul={sla.ZeroThresholdCount}");
        if (sla.NegativeThresholdCount > 0)
            reasons.Add($"seuil SLA négatif={sla.NegativeThresholdCount}");
        if (sla.AlreadyOverdueCount > 0)
            reasons.Add($"échéance déjà dépassée à la référence={sla.AlreadyOverdueCount}");
        if (sla.OutOfDomainCount > 0)
            reasons.Add($"seuil hors domaine pris en charge={sla.OutOfDomainCount}");

        var excluded = sla.PopulationTotal - sla.PopulationEligible;
        var findings = new List<string>
        {
            $"Exclusions SLA : population totale={sla.PopulationTotal}, tickets éligibles={sla.PopulationEligible}, exclus avant prédiction={excluded}."
        };
        if (excluded == 0)
        {
            if (reasons.Count > 0)
            {
                findings.Add(
                    "Exclusions SLA : les compteurs de motifs ne se réconcilient pas avec le nombre d'exclusions dérivé; les motifs ne sont pas interprétés.");
            }
            return findings;
        }

        findings.Add(reasons.Count > 0
            ? $"Exclusions SLA : motifs retenus par la classification du service (distincts des échecs de prédiction) : {string.Join(", ", reasons)}."
            : "Exclusions SLA : le détail des motifs n'est pas disponible dans les compteurs transmis.");
        return findings;
    }

    private static List<string> BuildPriorityHeatmapFindings(
        IReadOnlyCollection<ReportSlaPriorityCellDto> cells)
    {
        if (cells.Count == 0)
            return new List<string> { "Aucune prédiction SLA réussie n'est disponible pour construire cette matrice." };

        return cells
            .GroupBy(item => item.Priority)
            .Select(group =>
            {
                var denominator = group.Sum(item => item.Count);
                var cellsSummary = string.Join(
                    ", ",
                    group.OrderBy(item => item.RiskLevel, StringComparer.Ordinal)
                        .Select(item =>
                            $"{item.RiskLevel}={item.Count} ({FormatPercent(Percentage(item.Count, denominator))})"));
                var lowSample = denominator < ReportInsightService.PredictiveMinimumPopulation
                    ? $" Effectif prédictif faible (N<{ReportInsightService.PredictiveMinimumPopulation}); lecture descriptive uniquement."
                    : string.Empty;
                return $"Priorité {group.Key} : N={denominator} prédictions réussies; comptes/taux par niveau de risque : {cellsSummary}.{lowSample}";
            })
            .ToList();
    }

    private static List<string> BuildRealSatisfactionFindings(ReportRealSatisfactionDto real)
    {
        var missing = Math.Max(0, real.Population - real.NoteCount);
        return new List<string>
        {
            $"Notes enregistrées valides dans Ticket.Note : N={real.NoteCount}; tickets clôturés éligibles dans le périmètre analytique : N={real.Population}; sans note valide (absence ou note hors plage)={missing}; couverture={FormatPercent(real.Coverage)}.",
            "La distribution décrit les tickets ayant une note enregistrée; elle ne suppose pas que les répondants représentent tous les tickets clôturés."
        };
    }

    private static List<string> BuildSlaRiskGroupFindings(
        IReadOnlyCollection<ReportSlaRiskGroupDto> groups,
        bool byCategory)
    {
        if (groups.Count == 0)
            return new List<string> { "Aucun groupe éligible n'est disponible pour une comparaison de taux." };

        return groups
            .OrderBy(item => byCategory ? item.CategoryLabel : item.AgentLabel, StringComparer.Ordinal)
            .Select(item =>
            {
                var label = byCategory ? item.CategoryLabel ?? "inconnue" : item.AgentLabel;
                var failed = Math.Max(0, item.PopulationCount - item.PredictedCount);
                var coverage = Percentage(item.PredictedCount, item.PopulationCount);
                var rate = item.PredictedCount == 0 ? null : item.RiskRate;
                var rateSummary = rate.HasValue
                    ? $"{item.RiskCount}/{item.PredictedCount} prédictions réussies ({FormatPercent(rate)})"
                    : $"taux indisponible (N réussi=0; risques={item.RiskCount})";
                var lowSample = item.PredictedCount > 0 &&
                    item.PredictedCount < ReportInsightService.PredictiveMinimumPopulation
                    ? $" N faible (<{ReportInsightService.PredictiveMinimumPopulation}); interprétation descriptive uniquement."
                    : string.Empty;
                return $"{(byCategory ? "Catégorie" : "Agent")} {label} : {rateSummary}; SLA éligibles={item.PopulationCount}, succès={item.PredictedCount}, échecs={failed}, couverture={FormatPercent(coverage)}.{lowSample}";
            })
            .ToList();
    }

    private static double? Percentage(int numerator, int denominator) =>
        denominator == 0 ? null : (double)numerator / denominator * 100d;

    private static string FormatPercent(double? value) =>
        value.HasValue
            ? $"{value.Value.ToString("0.#", CultureInfo.GetCultureInfo("fr-FR"))} %"
            : "indisponible";

    private static string FormatNumber(double value) =>
        value.ToString("N1", CultureInfo.GetCultureInfo("fr-FR"));

    private static void AddNumericChart(
        ReportNarrativeContextDto context,
        ReportNarrativeContractManifest manifest,
        string chartId,
        string title,
        string purpose,
        string metric,
        string unit,
        IReadOnlyCollection<(string Label, double Value)> points,
        string dataNature,
        string population,
        string period,
        IReadOnlyList<string>? keyFindings = null,
        string? status = null)
    {
        if (!manifest.ChartIds.Contains(chartId))
            return;
        context.Charts.Add(new ReportNarrativeChartDto
        {
            ChartId = chartId,
            Title = title,
            Purpose = purpose,
            Metric = metric,
            Unit = unit,
            DataNature = dataNature,
            Population = population,
            Period = period,
            SourceId = $"report.chart.{chartId}",
            EvidenceIds = new List<string> { $"evidence.chart.{chartId}" },
            KeyFindings = keyFindings?.ToList() ?? new List<string>(),
            DataPoints = points.Select(item => new ReportNarrativeDataPointDto
            {
                Label = item.Label,
                Value = item.Value
            }).ToList(),
            Status = GetChartStatus(
                points.Count,
                status ?? (points.Count == 0 ? "INSUFFICIENT_DATA" : "AVAILABLE"))
        });
    }

    private static string GetChartStatus(int pointCount, string sourceStatus) =>
        pointCount == 0 && sourceStatus is "AVAILABLE" or "PARTIAL"
            ? "INSUFFICIENT_DATA"
            : sourceStatus;

    private static IReadOnlyList<string> GetPartialMonthFindings(
        ReportMetadataDto metadata,
        IEnumerable<string> periods)
    {
        var from = metadata.From.HasValue
            ? ReportPeriodHelper.ConvertToLocalTime(metadata.From.Value, metadata.TimeZone)
            : (DateTime?)null;
        var to = metadata.To.HasValue
            ? ReportPeriodHelper.ConvertToLocalTime(metadata.To.Value, metadata.TimeZone)
            : (DateTime?)null;
        var reference = ReportPeriodHelper.ConvertToLocalTime(metadata.ReferenceTime, metadata.TimeZone);

        return periods
            .Distinct(StringComparer.Ordinal)
            .Select(period => DateTime.TryParseExact(
                period,
                "yyyy-MM",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsed)
                    ? (Period: period, Start: new DateTime(parsed.Year, parsed.Month, 1))
                    : default)
            .Where(item => item.Start != default)
            .Where(item =>
            {
                var end = item.Start.AddMonths(1);
                return (from.HasValue && from.Value > item.Start) ||
                    (to.HasValue && to.Value < end) ||
                    reference < end;
            })
            .Select(item => $"La période du mois {item.Period} est partiellement observée; ses valeurs ne sont pas directement comparables à celles des mois complets.")
            .ToList();
    }

    private static string FormatPeriodRange(ReportMetadataDto metadata) =>
        $"{FormatPeriodBoundary(metadata.From)}/{FormatPeriodBoundary(metadata.To)}";

    private static string FormatPeriodInterval(ReportMetadataDto metadata) =>
        $"[{FormatPeriodBoundary(metadata.From)}, {FormatPeriodBoundary(metadata.To)})";

    private static string FormatPeriodBoundary(DateTime? boundary) =>
        boundary?.ToString("O", CultureInfo.InvariantCulture) ?? "unbounded";

    private static string NormalizeStatus(string status) =>
        status switch
        {
            "AVAILABLE" or "PARTIAL" or "NOT_AVAILABLE" or "INSUFFICIENT_DATA" or "FAILED" => status,
            "VALID" or "OK" => "AVAILABLE",
            "EMPTY_REPORT_POPULATION" => "NOT_AVAILABLE",
            "NO_VALID_RESOLUTION_DURATION" or "NO_RATINGS" => "INSUFFICIENT_DATA",
            _ => "INSUFFICIENT_DATA"
        };

    private static void AddTables(
        ReportNarrativeContextDto context,
        ReportResponseDto report,
        ReportNarrativeContractManifest manifest)
    {
        if (manifest.TableIds.Contains("topsis-ranking"))
        context.Tables.Add(new ReportNarrativeTableDto
        {
            TableId = "topsis-ranking",
            Title = "Classement TOPSIS actuel",
            Purpose = "Présenter les tickets ouverts éligibles à la priorisation actuelle.",
            RowCount = report.Topsis.Rankings.Count,
            DisplayedRows = report.Topsis.Rankings.Count,
            ImportantColumns = new() { "TicketId", "Rank", "ProximityCoefficient", "SlaRisk", "PredictedSatisfaction" },
            Filters = report.Topsis.AppliedFilters.Concat(report.Topsis.IgnoredFilters.Select(item => $"{item}:ignored")).ToList(),
            KeyAggregates = new()
            {
                $"Population={report.Topsis.TotalPopulation}",
                $"Eligible={report.Topsis.EligibleForRanking}",
                $"Excluded={report.Topsis.ExcludedCount}"
            },
            ImportantRows = report.Topsis.Rankings.Take(5)
                .Select(item => $"Rank={item.Rank}; TicketId={item.TicketId}; Coefficient={item.ProximityCoefficient.ToString("F4", CultureInfo.InvariantCulture)}")
                .ToList(),
            DataNature = "DERIVED"
            ,Status = "AVAILABLE"
            ,SourceId = "report.table.topsis-ranking"
            ,EvidenceIds = new List<string> { "evidence.table.topsis-ranking" }
            ,Limitations = new List<string> { "From, To et Status sont ignorés pour TOPSIS." }
        });
        if (manifest.TableIds.Contains("agent-workload"))
        context.Tables.Add(new ReportNarrativeTableDto
        {
            TableId = "agent-workload",
            Title = "Volumes actifs et clôturés par agent",
            Purpose = "Présenter séparément les tickets actifs du périmètre filtré et les tickets clôturés de la cohorte de création.",
            RowCount = report.Workload.Agents.Count,
            DisplayedRows = report.Workload.Agents.Count,
            ImportantColumns = new() { "AgentId", "ActiveTickets", "ClosedTickets" },
            KeyAggregates = new()
            {
                $"Tickets actifs à la référence : {report.Workload.Agents.Sum(item => item.ActiveTickets)}",
                $"Tickets clôturés dans la cohorte de création : {report.Workload.Agents.Sum(item => item.ClosedTickets)}"
            },
            DataNature = "OBSERVED"
            ,SourceId = "report.table.agent-workload"
            ,EvidenceIds = new List<string> { "evidence.table.agent-workload" }
            ,Limitations = new List<string> { "Les tickets actifs et les tickets clôturés ne sont pas additionnés ni interprétés comme une charge unique." }
        });
        AddRiskTable(context, manifest, "sla-risk-tickets", "Tickets à risque SLA actuels",
            "Présenter un échantillon paginé des tickets classés Eleve ou Critique.",
            report.PredictiveSla.RiskTickets.Count,
            new() { "TicketId", "Probability", "RiskLevel", "Priority", "SlaTarget" },
            report.PredictiveSla.RiskTickets.Take(5).Select(item =>
                $"TicketId={item.TicketId}; Probability={item.Probability.ToString("F3", CultureInfo.InvariantCulture)}").ToList(),
            "PREDICTED");
        AddRiskTable(context, manifest, "sla-risk-category", "Agrégation du risque SLA par catégorie",
            "Présenter les agrégations de risque actuelles par catégorie.",
            report.PredictiveSla.ByCategory.Count,
            new() { "Category", "PopulationCount", "RiskCount", "RiskRate", "AverageProbability" },
            report.PredictiveSla.ByCategory.Take(5).Select(item =>
                $"{item.CategoryLabel}: risk={item.RiskCount}; rate={item.RiskRate?.ToString("F2", CultureInfo.InvariantCulture)}").ToList(),
            "PREDICTED");
        AddRiskTable(context, manifest, "sla-risk-agent", "Agrégation du risque SLA par agent",
            "Présenter les agrégations de risque actuelles par agent sans conclure à la performance.",
            report.PredictiveSla.ByAgent.Count,
            new() { "Agent", "PopulationCount", "RiskCount", "RiskRate", "AverageProbability" },
            report.PredictiveSla.ByAgent.Take(5).Select(item =>
                $"{item.AgentLabel}: risk={item.RiskCount}; rate={item.RiskRate?.ToString("F2", CultureInfo.InvariantCulture)}").ToList(),
            "PREDICTED");
    }

    private static void AddRiskTable(
        ReportNarrativeContextDto context,
        ReportNarrativeContractManifest manifest,
        string tableId,
        string title,
        string purpose,
        int rowCount,
        List<string> columns,
        List<string> importantRows,
        string dataNature)
    {
        if (!manifest.TableIds.Contains(tableId))
            return;
        context.Tables.Add(new ReportNarrativeTableDto
        {
            TableId = tableId,
            Title = title,
            Purpose = purpose,
            RowCount = rowCount,
            DisplayedRows = Math.Min(rowCount, 100),
            ImportantColumns = columns,
            ImportantRows = importantRows,
            DataNature = dataNature,
            SourceId = $"report.table.{tableId}",
            EvidenceIds = new List<string> { $"evidence.table.{tableId}" },
            Status = rowCount == 0 ? "INSUFFICIENT_DATA" : "AVAILABLE",
            Limitations = new List<string> { "Les agrégations représentent uniquement la population prédictive courante." }
        });
    }

    private static void AddLimitations(
        ReportNarrativeContextDto context,
        ReportResponseDto report)
    {
        context.Limitations.Add(new ReportNarrativeLimitationDto
        {
            Code = "HISTORICAL_ML_UNAVAILABLE",
            Message = "Les tendances historiques des prédictions ML ne sont pas disponibles car les snapshots historiques ne sont pas persistés.",
            Source = "ModelMetrics/HistoricalML",
            Severity = "INFO",
            SourceId = "report.limitation.HISTORICAL_ML_UNAVAILABLE",
            EvidenceIds = new List<string> { "evidence.limitation.HISTORICAL_ML_UNAVAILABLE" }
        });
        foreach (var quality in report.DataQuality)
        {
            context.Limitations.Add(new ReportNarrativeLimitationDto
            {
                Code = quality.Code,
                Message = quality.Message,
                Source = quality.Metric,
                Severity = quality.Severity.ToUpperInvariant()
                ,SourceId = $"report.limitation.{quality.Code}"
                ,EvidenceIds = new List<string> { $"evidence.limitation.{quality.Code}" }
            });
        }
    }

    private static void AddEvidence(
        ReportNarrativeContextDto context,
        ReportResponseDto report)
    {
        foreach (var kpi in context.Kpis)
        {
            context.Evidence.Add(new ReportNarrativeEvidenceDto
            {
                EvidenceId = kpi.EvidenceIds.Single(),
                SourceType = "KPI",
                SourceId = kpi.SourceId,
                Label = kpi.Label,
                Value = kpi.Value,
                Unit = kpi.Unit,
                DataNature = kpi.DataNature,
                Population = report.Scopes.AnalyticsScope,
                Period = kpi.Period,
                Comparison = kpi.PreviousValue?.ToString(CultureInfo.InvariantCulture),
                Status = kpi.Status,
                ClaimAllowed = kpi.Status == "AVAILABLE"
            });
        }

        foreach (var item in report.Insights)
        {
            context.Evidence.Add(new ReportNarrativeEvidenceDto
            {
                EvidenceId = $"evidence.insight.{item.Id}",
                SourceType = "INSIGHT",
                SourceId = item.SourceId,
                Label = item.Title,
                Value = item.Value,
                Unit = item.Unit,
                DataNature = item.DataNature,
                Population = item.Population,
                Period = item.Period,
                Status = item.Status,
                ClaimAllowed = item.Status == "AVAILABLE"
            });
        }

        foreach (var alert in report.Alerts)
        {
            context.Evidence.Add(new ReportNarrativeEvidenceDto
            {
                EvidenceId = alert.EvidenceIds.Single(),
                SourceType = "ALERT",
                SourceId = alert.SourceId,
                Label = alert.Title,
                Value = alert.CurrentValue,
                Unit = alert.Metric,
                DataNature = alert.DataNature,
                Population = alert.AffectedPopulation.ToString(CultureInfo.InvariantCulture),
                Period = report.Scopes.PredictiveAsOf?.ToString("O", CultureInfo.InvariantCulture) ?? "unavailable",
                Status = alert.Status,
                ClaimAllowed = alert.Status == "AVAILABLE"
            });
        }

        foreach (var chart in context.Charts)
            context.Evidence.Add(new ReportNarrativeEvidenceDto
            {
                EvidenceId = chart.EvidenceIds.Single(),
                SourceType = "CHART",
                SourceId = chart.SourceId,
                Label = chart.Title,
                DataNature = chart.DataNature,
                Population = chart.Population,
                Period = chart.Period,
                Status = chart.Status,
                ClaimAllowed = chart.Status == "AVAILABLE"
            });

        foreach (var table in context.Tables)
            context.Evidence.Add(new ReportNarrativeEvidenceDto
            {
                EvidenceId = table.EvidenceIds.Single(),
                SourceType = "TABLE",
                SourceId = table.SourceId,
                Label = table.Title,
                Value = table.RowCount,
                Unit = "rows",
                DataNature = table.DataNature,
                Status = table.Status,
                ClaimAllowed = table.Status == "AVAILABLE"
            });

        foreach (var limitation in context.Limitations)
            context.Evidence.Add(new ReportNarrativeEvidenceDto
            {
                EvidenceId = limitation.EvidenceIds.Single(),
                SourceType = "LIMITATION",
                SourceId = limitation.SourceId,
                Label = limitation.Code,
                DataNature = limitation.DataNature,
                Status = limitation.Status,
                ClaimAllowed = false
            });
    }
}
