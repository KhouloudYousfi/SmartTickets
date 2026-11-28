using System.Globalization;
using SmartTickets.Core.DTOs.Report;

namespace SmartTickets.Infrastructure.Services;

public sealed class ReportAlertService
{
    public IReadOnlyList<ReportAlertDto> Generate(
        ReportResponseDto report,
        ReportPredictiveAggregationResult predictive)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(predictive);

        var alerts = new List<ReportAlertDto>();
        var riskCount = report.PredictiveSla.RiskCount;
        if (riskCount > 0)
        {
            var successes = report.PredictiveSla.PredictionsSucceeded;
            var riskRate = report.PredictiveSla.RiskRate;
            var criticalShare = riskCount > 0
                ? (double)report.PredictiveSla.CriticalRiskCount / riskCount * 100d
                : 0d;
            var provisionalCriticalDominance = successes >= 30 &&
                                               riskRate >= 20d &&
                                               criticalShare >= 60d;
            var severity = provisionalCriticalDominance
                ? "HIGH"
                : successes >= 30
                    ? "MEDIUM"
                    : "WARNING";
            var reason = provisionalCriticalDominance
                ? "Plusieurs tickets ont une prédiction SLA Critique; la règle provisoire de revue sert de repère de signalement, non une cible approuvée."
                : successes < 30
                    ? "Le faible nombre de prédictions réussies (petit échantillon) limite la portée de cette mesure."
                    : "Les prédictions positives décrivent une exposition actuelle, sans confirmer un dépassement historique.";
            alerts.Add(new ReportAlertDto
            {
                Id = "ALERT_PREDICTIVE_SLA_RISK",
                Title = "Risque SLA actuel à examiner",
                Severity = severity,
                Category = "SLA",
                Message = $"{riskCount} ticket(s) sur {successes} prédictions SLA réussies ont un verdict prédictif positif.",
                Reason = reason,
                Evidence = $"RiskCount={riskCount}; PredictionsSucceeded={successes}; RiskRate={Format(report.PredictiveSla.RiskRate)}%; PredictiveAsOf={report.PredictiveSla.PredictiveAsOf:O}.",
                Metric = "PredictiveSla.RiskRate",
                CurrentValue = report.PredictiveSla.RiskRate,
                Threshold = null,
                ThresholdType = "ALERT_TRIGGER_THRESHOLD_NOT_AVAILABLE",
                Source = "PredictiveSla",
                SourceId = "report.alert.ALERT_PREDICTIVE_SLA_RISK",
                EvidenceIds = new List<string> { "evidence.alert.ALERT_PREDICTIVE_SLA_RISK" },
                DataNature = "PREDICTED",
                AffectedPopulation = riskCount,
                RecommendedAction = "Examiner les tickets ouverts dont la prédiction est Élevée ou Critique et vérifier leur niveau de risque, leur priorité et les éléments déjà enregistrés."
            });
        }

        var failures = report.PredictiveSla.PredictionsFailed +
                       report.PredictiveSatisfaction.PredictionsFailed;
        if (failures > 0)
        {
            alerts.Add(new ReportAlertDto
            {
                Id = "ALERT_PREDICTION_FAILURES",
                Title = "Couverture prédictive partielle",
                Severity = "WARNING",
                Category = "DATA_QUALITY",
                Message = "Des prédictions SLA et/ou de satisfaction ont échoué; consultez les compteurs par domaine.",
                Reason = "Les échecs sont indiqués pour aider à interpréter la couverture disponible; les compteurs par domaine ne sont pas dédupliqués par ticket.",
                Evidence = $"SlaFailures={report.PredictiveSla.PredictionsFailed}; SatisfactionFailures={report.PredictiveSatisfaction.PredictionsFailed}.",
                Metric = "PredictiveCoverage",
                CurrentValue = failures,
                Source = "PredictiveAggregation",
                SourceId = "report.alert.ALERT_PREDICTION_FAILURES",
                EvidenceIds = new List<string> { "evidence.alert.ALERT_PREDICTION_FAILURES" },
                DataNature = "PREDICTED",
                AffectedPopulation = failures,
                RecommendedAction = "Interpréter les indicateurs prédictifs avec la couverture affichée et examiner les tickets sans prédiction."
            });
        }

        return alerts;
    }

    private static string Format(double? value) =>
        value?.ToString("F2", CultureInfo.InvariantCulture) ?? "null";
}
