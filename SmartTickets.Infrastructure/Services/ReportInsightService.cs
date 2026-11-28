using System.Globalization;
using SmartTickets.Core.DTOs.Report;

namespace SmartTickets.Infrastructure.Services;

public sealed class ReportInsightService
{
    private const double MaterialRatePercent = 20d;
    private const double CategoryConcentrationPercent = 30d;
    private const double ResolutionTailRatio = 1.5d;
    internal const int PredictiveMinimumPopulation = 30;

    public IReadOnlyList<ReportInsightDto> Analyze(
        ReportResponseDto report,
        ReportPredictiveAggregationResult predictive)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(predictive);

        var insights = new List<ReportInsightDto>();
        AddKpiChanges(report, insights);
        AddResolutionObservation(report, insights);
        AddSlaObservation(report, insights);
        AddSatisfactionObservation(report, insights);
        AddContributionObservation(report, insights);
        AddPredictiveInsights(report, predictive, insights);
        AddDataQualityInsights(report, predictive, insights);
        return insights.Select(Enrich).ToList();
    }

    private static ReportInsightDto Enrich(ReportInsightDto insight) =>
        new()
        {
            Id = insight.Id,
            Family = insight.Family,
            Type = insight.Type,
            Title = insight.Title,
            Description = insight.Description,
            Statement = string.IsNullOrWhiteSpace(insight.Statement) ? insight.Description : insight.Statement,
            Priority = insight.Priority,
            Severity = insight.Priority,
            Evidence = insight.Evidence,
            Population = insight.Population,
            CurrentValue = insight.CurrentValue,
            PreviousValue = insight.PreviousValue,
            Change = insight.Change,
            Metric = insight.Type,
            Unit = insight.Type.Contains("SATISFACTION", StringComparison.OrdinalIgnoreCase) ? "note" : "count",
            Period = insight.Population,
            SourceSection = insight.Family,
            SourceId = $"report.insight.{insight.Id}",
            EvidenceIds = insight.EvidenceIds.Count > 0 ? insight.EvidenceIds.ToList() : new List<string> { $"evidence.insight.{insight.Id}" },
            DataNature = insight.Family.Equals("PREDICTIVE", StringComparison.OrdinalIgnoreCase)
                ? "PREDICTED"
                : string.IsNullOrWhiteSpace(insight.DataNature) ? "DERIVED" : insight.DataNature,
            Status = string.IsNullOrWhiteSpace(insight.Status) ? "AVAILABLE" : insight.Status,
            SemanticCategory = insight.SemanticCategory,
            FindingType = insight.FindingType,
            Category = insight.Category,
            PopulationCount = insight.PopulationCount,
            NoteCount = insight.NoteCount,
            Numerator = insight.Numerator,
            CompliantCount = insight.CompliantCount,
            Rate = insight.Rate,
            SecondaryCount = insight.SecondaryCount,
            AverageMinutes = insight.AverageMinutes,
            MedianMinutes = insight.MedianMinutes,
            P25Minutes = insight.P25Minutes,
            P75Minutes = insight.P75Minutes,
            P90Minutes = insight.P90Minutes,
            PredictiveAsOf = insight.PredictiveAsOf,
            FindingState = DetermineState(insight)
        };

    private static string DetermineState(ReportInsightDto insight) =>
        insight.FindingType switch
        {
            "CURRENT_SLA_RISK" when insight.PopulationCount < 30 => "INSUFFICIENT_DATA",
            "CURRENT_SLA_RISK" when insight.Rate < 20d => "NO_MATERIAL_RISK",
            "CURRENT_SLA_RISK" when insight.Rate >= 40d && CriticalShare(insight) < 60d => "HIGH_EXPOSURE",
            "CURRENT_SLA_RISK" when insight.Rate >= 20d && CriticalShare(insight) >= 60d => "CRITICAL_DOMINANT",
            "CURRENT_SLA_RISK" => "MATERIAL_EXPOSURE",
            "HISTORICAL_SLA_DEGRADATION" when insight.PopulationCount < 30 => "INSUFFICIENT_DATA",
            "HISTORICAL_SLA_DEGRADATION" when insight.Rate is null => "INSUFFICIENT_DATA",
            "HISTORICAL_SLA_DEGRADATION" when 100d - insight.Rate.Value >= 95d => "STRONG_COMPLIANCE",
            "HISTORICAL_SLA_DEGRADATION" when 100d - (insight.Rate ?? 0d) >= 85d => "ACCEPTABLE_COMPLIANCE",
            "HISTORICAL_SLA_DEGRADATION" when 100d - (insight.Rate ?? 0d) >= 70d => "DEGRADED_COMPLIANCE",
            "HISTORICAL_SLA_DEGRADATION" => "SEVERELY_DEGRADED_COMPLIANCE",
            "REAL_SATISFACTION_ISSUE" when
                (insight.NoteCount > 0 ? insight.NoteCount : insight.PopulationCount) == 0 => "INSUFFICIENT_DATA",
            "REAL_SATISFACTION_ISSUE" when
                (insight.NoteCount > 0 ? insight.NoteCount : insight.PopulationCount) < 30 => "INSUFFICIENT_DATA",
            "REAL_SATISFACTION_ISSUE" when insight.Rate >= 40d => "SEVERE_UNFAVORABLE",
            "REAL_SATISFACTION_ISSUE" when insight.Rate >= 20d => "MATERIAL_UNFAVORABLE",
            "REAL_SATISFACTION_ISSUE" => "NO_UNFAVORABLE_SIGNAL",
            "PREDICTED_SATISFACTION_SIGNAL" when insight.PopulationCount < PredictiveMinimumPopulation => "INSUFFICIENT_DATA",
            "PREDICTED_SATISFACTION_SIGNAL" when insight.Rate >= 40d => "SEVERE_UNFAVORABLE",
            "PREDICTED_SATISFACTION_SIGNAL" when insight.Rate >= 20d => "MATERIAL_UNFAVORABLE",
            "PREDICTED_SATISFACTION_SIGNAL" => "NO_UNFAVORABLE_SIGNAL",
            "ACTIVITY_BACKLOG_GAP" when insight.PopulationCount == 0 => "INSUFFICIENT_DATA",
            "ACTIVITY_BACKLOG_GAP" when insight.Rate >= 20d => "SEVERE_BACKLOG",
            "ACTIVITY_BACKLOG_GAP" when insight.Rate >= 10d => "MATERIAL_BACKLOG",
            "ACTIVITY_BACKLOG_GAP" => "NO_MATERIAL_BACKLOG",
            "RESOLUTION_TAIL" when insight.PopulationCount < 30 || insight.Rate is null => "INSUFFICIENT_DATA",
            "RESOLUTION_TAIL" when insight.Rate >= 2d => "SEVERE_TAIL",
            "RESOLUTION_TAIL" when insight.Rate >= 1.5d => "MATERIAL_TAIL",
            "RESOLUTION_TAIL" => "NORMAL_DISPERSION",
            "CATEGORY_CONCENTRATION" when insight.PopulationCount < 30 => "INSUFFICIENT_DATA",
            "CATEGORY_CONCENTRATION" when insight.Rate >= 50d => "SEVERE_CONCENTRATION",
            "CATEGORY_CONCENTRATION" when insight.Rate >= 30d => "MATERIAL_CONCENTRATION",
            "CATEGORY_CONCENTRATION" => "NO_MATERIAL_CONCENTRATION",
            "WORKLOAD_OVERLOAD_SIGNAL" when insight.PopulationCount < 10 => "INSUFFICIENT_DATA",
            "WORKLOAD_OVERLOAD_SIGNAL" when insight.Rate >= 2d => "SEVERE_CONCENTRATION",
            "WORKLOAD_OVERLOAD_SIGNAL" when insight.Rate >= 1.5d => "MATERIAL_CONCENTRATION",
            "WORKLOAD_OVERLOAD_SIGNAL" => "BALANCED",
            _ => string.Empty
        };

    private static double CriticalShare(ReportInsightDto insight) =>
        insight.Numerator <= 0 ? 0d : (double)insight.SecondaryCount / insight.Numerator * 100d;

    private static void AddKpiChanges(
        ReportResponseDto report,
        ICollection<ReportInsightDto> insights)
    {
        foreach (var kpi in report.Kpis.Items.Where(item =>
                     item.Value is not null &&
                     item.PreviousValue is not null &&
                     item.Direction is "UP" or "DOWN" or "STABLE"))
        {
            var currentValue = kpi.Value.GetValueOrDefault();
            var previousValue = kpi.PreviousValue.GetValueOrDefault();
            var wording = kpi.Direction switch
            {
                "UP" => "a augmenté",
                "DOWN" => "a diminué",
                _ => "est resté stable"
            };

            insights.Add(new ReportInsightDto
            {
                Id = $"ANALYTIC_KPI_CHANGE_{kpi.Key}",
                Family = "ANALYTIC",
                Type = "ANALYTIC_KPI_CHANGE",
                Title = $"Evolution de {kpi.Label}",
                Description = $"{kpi.Label} {wording} par rapport à la période précédente.",
                Evidence = FormatChange(currentValue, previousValue, kpi.Unit),
                Population = "ANALYTICS_FILTERED_CREATION_POPULATION",
                CurrentValue = kpi.Value,
                PreviousValue = kpi.PreviousValue,
                Change = kpi.AbsoluteChange
            });
        }
    }

    private static void AddContributionObservation(
        ReportResponseDto report,
        ICollection<ReportInsightDto> insights)
    {
        var contribution = report.Contributions
            .OrderBy(item => item.Rank)
            .FirstOrDefault();
        if (contribution is null)
            return;

        insights.Add(new ReportInsightDto
        {
            Id = "ANALYTIC_CONTRIBUTION_TOP_CATEGORY",
            Family = "ANALYTIC",
            Type = "ANALYTIC_CONTRIBUTION",
            Title = "Contribution principale au volume",
            Description = $"La catégorie {contribution.Category} représente la contribution volumique la plus élevée observée.",
            Evidence = $"Category={contribution.Category}; Count={contribution.Count}; Share={contribution.Share.ToString("F2", CultureInfo.InvariantCulture)}%; Rank={contribution.Rank}.",
            Population = "ANALYTICS_FILTERED_CREATION_POPULATION",
            CurrentValue = contribution.Share,
            SemanticCategory = contribution.Share >= CategoryConcentrationPercent ? "MATERIAL_ANALYTICAL_FINDING" : "DATA_AVAILABILITY_NOTE",
            FindingType = "CATEGORY_CONCENTRATION",
            PopulationCount = report.Kpis.TotalTickets,
            Numerator = contribution.Count,
            Rate = contribution.Share,
            Category = contribution.Category
        });
    }

    private static void AddResolutionObservation(
        ReportResponseDto report,
        ICollection<ReportInsightDto> insights)
    {
        if (report.Resolution.ClosedCount == 0 ||
            report.Resolution.AverageMinutes is null &&
            report.Resolution.MedianMinutes is null)
            return;

        insights.Add(new ReportInsightDto
        {
            Id = "ANALYTIC_RESOLUTION_OBSERVED",
            Family = "ANALYTIC",
            Type = "ANALYTIC_RESOLUTION",
            Title = "Résolution observée",
            Description = "Les indicateurs de résolution sont disponibles pour les tickets clôturés de la population filtrée.",
            Evidence = $"ClosedCount={report.Resolution.ClosedCount}; ValidDurationCount={report.Resolution.ValidDurationCount}; AverageMinutes={Format(report.Resolution.AverageMinutes)}; MedianMinutes={Format(report.Resolution.MedianMinutes)}; P25Minutes={Format(report.Resolution.P25Minutes)}; P75Minutes={Format(report.Resolution.P75Minutes)}; P90Minutes={Format(report.Resolution.P90Minutes)}.",
            Population = "ANALYTICS_FILTERED_CREATION_POPULATION",
            CurrentValue = report.Resolution.AverageMinutes ?? report.Resolution.MedianMinutes,
            SemanticCategory = report.Resolution.ValidDurationCount >= 30 &&
                               report.Resolution.MedianMinutes > 0 &&
                               report.Resolution.P90Minutes is not null &&
                               report.Resolution.MedianMinutes is not null &&
                               report.Resolution.P90Minutes >= report.Resolution.MedianMinutes * ResolutionTailRatio
                ? "MATERIAL_ANALYTICAL_FINDING"
                : "DATA_AVAILABILITY_NOTE",
            FindingType = "RESOLUTION_TAIL",
            PopulationCount = report.Resolution.ValidDurationCount,
            Numerator = report.Resolution.ValidDurationCount,
            Rate = report.Resolution.MedianMinutes is double median &&
                   double.IsFinite(median) &&
                   median > 0 &&
                   report.Resolution.P90Minutes is double p90 &&
                   double.IsFinite(p90) &&
                   p90 >= 0
                ? p90 / median
                : null,
            AverageMinutes = ValidDurationMetric(report.Resolution.AverageMinutes),
            MedianMinutes = ValidDurationMetric(report.Resolution.MedianMinutes),
            P25Minutes = ValidDurationMetric(report.Resolution.P25Minutes),
            P75Minutes = ValidDurationMetric(report.Resolution.P75Minutes),
            P90Minutes = ValidDurationMetric(report.Resolution.P90Minutes)
        });
    }

    private static double? ValidDurationMetric(double? value) =>
        value is double number && double.IsFinite(number) && number >= 0
            ? number
            : null;

    private static void AddSlaObservation(
        ReportResponseDto report,
        ICollection<ReportInsightDto> insights)
    {
        var sla = report.Sla;
        if (sla.TotalEligibleTickets == 0 || sla.ComplianceRate is null)
            return;
        var breachRate = sla.BreachRate ??
                         Percentage(sla.BreachedCount, sla.TotalEligibleTickets);

        insights.Add(new ReportInsightDto
        {
            Id = "ANALYTIC_SLA_OBSERVED",
            Family = "ANALYTIC",
            Type = "ANALYTIC_SLA",
            Title = "SLA observé",
            Description = "La conformité SLA observée est disponible pour les tickets disposant d'un seuil valide.",
            Evidence = $"CompliantCount={sla.CompliantCount}; BreachedCount={sla.BreachedCount}; TotalEligibleTickets={sla.TotalEligibleTickets}; ComplianceRate={Format(sla.ComplianceRate)}%.",
            Population = "ANALYTICS_FILTERED_CREATION_POPULATION",
            CurrentValue = sla.ComplianceRate,
            SemanticCategory = sla.TotalEligibleTickets >= 30 && breachRate > 15d
                ? "MATERIAL_ANALYTICAL_FINDING"
                : "DATA_AVAILABILITY_NOTE",
            FindingType = "HISTORICAL_SLA_DEGRADATION",
            PopulationCount = sla.TotalEligibleTickets,
            Numerator = sla.BreachedCount,
            CompliantCount = sla.CompliantCount,
            Rate = breachRate
        });
    }

    private static void AddSatisfactionObservation(
        ReportResponseDto report,
        ICollection<ReportInsightDto> insights)
    {
        var satisfaction = report.Satisfaction.Real;
        if (satisfaction.Population == 0 ||
            satisfaction.NoteCount <= 0 ||
            satisfaction.NoteCount > satisfaction.Population ||
            satisfaction.Average is null)
            return;
        var unfavorableCount = satisfaction.Distribution
            .Where(item => item.Note <= 2)
            .Sum(item => item.Count);
        if (unfavorableCount > satisfaction.NoteCount ||
            satisfaction.Distribution.Sum(item => item.Count) != satisfaction.NoteCount)
            return;
        var unfavorableRate = Percentage(unfavorableCount, satisfaction.NoteCount);

        insights.Add(new ReportInsightDto
        {
            Id = "ANALYTIC_SATISFACTION_OBSERVED",
            Family = "ANALYTIC",
            Type = "ANALYTIC_SATISFACTION",
            Title = "Satisfaction historique enregistrée",
            Description = "Les statistiques historiques sont calculées à partir des notes enregistrées dans les tickets clôturés de la population filtrée.",
            Evidence = $"Population={satisfaction.Population}; NoteCount={satisfaction.NoteCount}; Average={Format(satisfaction.Average)}; DistributionCount={satisfaction.Distribution.Sum(item => item.Count)}.",
            Population = "ANALYTICS_FILTERED_CREATION_POPULATION",
            CurrentValue = satisfaction.Average,
            SemanticCategory = satisfaction.NoteCount >= 30 && unfavorableRate >= MaterialRatePercent ? "MATERIAL_ANALYTICAL_FINDING" : "DATA_AVAILABILITY_NOTE",
            FindingType = "REAL_SATISFACTION_ISSUE",
            PopulationCount = satisfaction.Population,
            NoteCount = satisfaction.NoteCount,
            Numerator = unfavorableCount,
            Rate = unfavorableRate
        });
    }

    private static void AddPredictiveInsights(
        ReportResponseDto report,
        ReportPredictiveAggregationResult predictive,
        ICollection<ReportInsightDto> insights)
    {
        if (predictive.SlaPredictionsSucceeded > 0 && predictive.SlaRiskCount > 0)
        {
            insights.Add(new ReportInsightDto
            {
                Id = "PREDICTIVE_SLA_RISK_PRESENT",
                Family = "PREDICTIVE",
                Type = "PREDICTIVE_SLA_RISK",
                Title = "Risque SLA prédictif actuel",
                Description = $"{predictive.SlaRiskCount} verdict(s) binaire(s) positif(s) parmi {predictive.SlaPredictionsSucceeded} prédictions SLA réussies constituent un signal prédictif actuel de risque SLA.",
                Evidence = $"RiskCount={predictive.SlaRiskCount}; PredictionsSucceeded={predictive.SlaPredictionsSucceeded}; RiskRate={Format(Percentage(predictive.SlaRiskCount, predictive.SlaPredictionsSucceeded))}%; Coverage={Format(Percentage(predictive.SlaPredictionsSucceeded, predictive.SlaPopulationEligible))}%; PredictiveAsOf={predictive.PredictiveAsOf:O}.",
                Population = "CURRENT_SLA_ELIGIBLE_PREDICTIVE_TICKETS",
                CurrentValue = predictive.SlaRiskCount,
                SemanticCategory = predictive.SlaPredictionsSucceeded >= PredictiveMinimumPopulation &&
                                   Percentage(predictive.SlaRiskCount, predictive.SlaPredictionsSucceeded) >= MaterialRatePercent
                    ? "PREDICTIVE_SIGNAL"
                    : "DATA_AVAILABILITY_NOTE",
                FindingType = "CURRENT_SLA_RISK",
                PopulationCount = predictive.SlaPredictionsSucceeded,
                Numerator = predictive.SlaRiskCount,
                Rate = Percentage(predictive.SlaRiskCount, predictive.SlaPredictionsSucceeded),
                SecondaryCount = predictive.SlaCriticalRiskCount,
                PredictiveAsOf = predictive.PredictiveAsOf
            });
        }

        if (predictive.SatisfactionPredictionsSucceeded > 0 &&
            predictive.SatisfactionUnfavorableCount > 0)
        {
            insights.Add(new ReportInsightDto
            {
                Id = "PREDICTIVE_SATISFACTION_UNFAVORABLE",
                Family = "PREDICTIVE",
                Type = "PREDICTIVE_SATISFACTION",
                Title = "Signal prédictif de satisfaction défavorable",
                Description = $"{predictive.SatisfactionUnfavorableCount} prédiction(s) réussie(s) constituent un signal prédictif actuel de satisfaction défavorable.",
                Evidence = $"UnfavorableCount={predictive.SatisfactionUnfavorableCount}; PredictionsSucceeded={predictive.SatisfactionPredictionsSucceeded}; UnfavorableRate={Format(Percentage(predictive.SatisfactionUnfavorableCount, predictive.SatisfactionPredictionsSucceeded))}%; Coverage={Format(Percentage(predictive.SatisfactionPredictionsSucceeded, predictive.PopulationEligible))}%; PredictiveAsOf={predictive.PredictiveAsOf:O}.",
                Population = "CURRENT_PREDICTED_SATISFACTION_POPULATION",
                CurrentValue = predictive.SatisfactionUnfavorableCount,
                SemanticCategory = predictive.SatisfactionPredictionsSucceeded >= PredictiveMinimumPopulation &&
                                   Percentage(predictive.SatisfactionUnfavorableCount, predictive.SatisfactionPredictionsSucceeded) >= MaterialRatePercent
                    ? "PREDICTIVE_SIGNAL"
                    : "DATA_AVAILABILITY_NOTE",
                FindingType = "PREDICTED_SATISFACTION_SIGNAL",
                PopulationCount = predictive.SatisfactionPredictionsSucceeded,
                Numerator = predictive.SatisfactionUnfavorableCount,
                Rate = Percentage(predictive.SatisfactionUnfavorableCount, predictive.SatisfactionPredictionsSucceeded)
            });
        }
    }

    private static void AddDataQualityInsights(
        ReportResponseDto report,
        ReportPredictiveAggregationResult predictive,
        ICollection<ReportInsightDto> insights)
    {
        foreach (var quality in report.DataQuality)
        {
            insights.Add(new ReportInsightDto
            {
                Id = $"DATA_QUALITY_{quality.Code}",
                Family = "DATA_QUALITY",
                Type = "DATA_QUALITY",
                Title = quality.Code,
                Description = quality.Message,
                Evidence = $"Metric={quality.Metric}; Count={quality.Count}; Severity={quality.Severity}.",
                Population = "ANALYTICS_FILTERED_CREATION_POPULATION"
            });
        }

        if (predictive.SlaPredictionsFailed > 0 ||
            predictive.SatisfactionPredictionsFailed > 0)
        {
            insights.Add(new ReportInsightDto
            {
                Id = "DATA_QUALITY_PREDICTION_FAILURE",
                Family = "DATA_QUALITY",
                Type = "DATA_QUALITY",
                Title = "Prédictions partielles",
                Description = "Une partie des tickets éligibles ne dispose pas d'une prédiction réussie.",
                Evidence = $"SlaFailed={predictive.SlaPredictionsFailed}; SatisfactionFailed={predictive.SatisfactionPredictionsFailed}.",
                Population = "CURRENT_PREDICTIVE_REPORT_POPULATION"
            });
        }
    }

    private static string FormatChange(double current, double previous, string unit) =>
        $"Current={current.ToString("F2", CultureInfo.InvariantCulture)} {unit}; Previous={previous.ToString("F2", CultureInfo.InvariantCulture)} {unit}.";

    private static double? Percentage(int numerator, int denominator) =>
        denominator == 0 ? null : (double)numerator / denominator * 100d;

    private static string Format(double? value) =>
        value?.ToString("F2", CultureInfo.InvariantCulture) ?? "null";
}
