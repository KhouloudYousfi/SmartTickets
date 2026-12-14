using SmartTickets.ML.Ranking.DTOs;
using SmartTickets.Core.DTOs.Report;
using SmartTickets.Core.Enums;

namespace SmartTickets.ML.DTOs;

/// <summary>
/// DTO pour le tableau de bord predictif.
/// Agrege les metriques et predictions pour l'affichage.
/// Modeles actifs : SlaRisk, Satisfaction.
/// </summary>
public class DashboardPredictifDTO
{
    public ReportResponseDto? Report { get; set; }
    public PredictivePopulationDTO Population { get; set; } = new();
    public PredictiveKpisDTO Kpis { get; set; } = new();
    public List<PredictionDistributionDTO> SlaDistribution { get; set; } = new();
    public List<PredictionDistributionDTO> SatisfactionDistribution { get; set; } = new();
    public List<AgentRiskAggregationDTO> AgentRiskAggregations { get; set; } = new();
    public List<AgentSatisfactionAggregationDTO> AgentSatisfactionAggregations { get; set; } = new();
    public List<CategoryRiskAggregationDTO> CategoryRiskAggregations { get; set; } = new();
    public List<UrgencyBucketDTO> UrgencyBuckets { get; set; } = new();
    public List<CategorySatisfactionAggregationDTO> CategorySatisfactionAggregations { get; set; } = new();
    public List<AgentDoubleRiskAggregationDTO> DoubleRiskAggregations { get; set; } = new();
    public List<RiskCombinationDTO> RiskCombinations { get; set; } = new();
    public PredictiveScatterDTO Scatter { get; set; } = new();
    public List<PredictiveSlaTicketDTO> TopSlaTickets { get; set; } = new();
    public List<PredictiveSatisfactionTicketDTO> TopSatisfactionTickets { get; set; } = new();
    /// <summary>
    /// Nombre total de tickets ouverts.
    /// </summary>
    public int TicketsOuverts { get; set; }

    /// <summary>
    /// Nombre de tickets a risque SLA eleve.
    /// </summary>
    public int TicketsRisqueSlaEleve { get; set; }

    /// <summary>
    /// Moyenne de satisfaction predite, ou null si aucun resultat n'est disponible.
    /// </summary>
    public float? SatisfactionMoyennePredite { get; set; }

    /// <summary>
    /// Top 5 tickets prioritaires (classement TOPSIS MCDM).
    /// </summary>
    public List<RankingResponse> TopPrioritaires { get; set; } = new();
    public List<UnrankedTicketResponse> TopPrioritairesNonClasses { get; set; } = new();

    /// <summary>
    /// Metriques des modeles ML.
    /// </summary>
    public ModelMetricsDTO ModelMetrics { get; set; } = new();

    /// <summary>
    /// Nombre de predictions SLA prospectives valides.
    /// Les tickets deja hors delai restent visibles comme etat operationnel, sans contribuer a ce total.
    /// </summary>
    public int TicketsAnalysesPourSla { get; set; }

    /// <summary>
    /// Taux de couverture des predictions SLA disponibles sur les tickets ouverts.
    /// </summary>
    public double CouvertureSla { get; set; }

    /// <summary>
    /// Indique si le KPI SLA est incomplet a cause d'echecs de prediction.
    /// </summary>
    public bool EchantillonSlaTronque { get; set; }

    /// <summary>
    /// Timestamp de generation du dashboard.
    /// </summary>
    public DateTime GeneratedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Ticket-level SLA prediction shown in the predictive dashboard.
/// </summary>
public sealed class PredictiveSlaTicketDTO
{
    public int TicketId { get; init; }
    public string TitreTicket { get; init; } = string.Empty;
    public string NomClient { get; init; } = string.Empty;
    public string Categorie { get; init; } = string.Empty;
    public float? RisqueSla { get; init; }
    public NiveauRisque? NiveauRisque { get; init; }
    public bool SlaAlreadyOverdue { get; init; }
    public bool? SlaBreachObserved { get; init; }
    public int Rank { get; init; }
}

/// <summary>
/// Ticket-level satisfaction prediction shown in the predictive dashboard.
/// </summary>
public sealed class PredictiveSatisfactionTicketDTO
{
    public int TicketId { get; init; }
    public string TitreTicket { get; init; } = string.Empty;
    public string NomClient { get; init; } = string.Empty;
    public string Categorie { get; init; } = string.Empty;
    public float SatisfactionPredite { get; init; }
    public NiveauSatisfaction NiveauSatisfaction { get; init; }
    public int Rank { get; init; }
}

public class PredictivePopulationDTO
{
    public int TotalOpenTickets { get; set; }
    public int FullyAnalyzedTickets { get; set; }
    public int SlaPredictionsSucceeded { get; set; }
    public int SlaPredictionsFailed { get; set; }
    public int SlaPredictionsOutOfDomain { get; set; }
    public int SatisfactionPredictionsSucceeded { get; set; }
    public int SatisfactionPredictionsFailed { get; set; }
    public int IncompletePredictionTickets { get; set; }
    public double SlaCoverage { get; set; }
    public double SatisfactionCoverage { get; set; }
    public double CombinedCoverage { get; set; }
}

public class PredictiveKpisDTO
{
    public int TicketsAnalyzed { get; set; }
    public int HighOrCriticalSlaRisk { get; set; }
    public int CriticalSlaRisk { get; set; }
    public int AlreadyOverdueSlaTickets { get; set; }
    public double? AveragePredictedSatisfaction { get; set; }
    public int PredictedUnfavorableSatisfaction { get; set; }
    public double CombinedPredictionCoverage { get; set; }
}

/// <summary>
/// Metriques des modeles ML pour le dashboard.
/// Modeles actifs : SlaRisk, Satisfaction.
/// </summary>
public class ModelMetricsDTO
{
    public Dictionary<string, ModelTrainingSummaryDTO> Models { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Modele de risque SLA charge.
    /// </summary>
    public bool SlaModelLoaded { get; set; }

    /// <summary>
    /// Modele de satisfaction charge.
    /// </summary>
    public bool SatisfactionModelLoaded { get; set; }

    /// <summary>
    /// Date du dernier entrainement.
    /// </summary>
    public DateTime? LastTrainingDate { get; set; }

    /// <summary>
    /// Nombre total de predictions effectuees.
    /// </summary>
    public long TotalPredictions { get; set; }
}

public class ModelTrainingSummaryDTO
{
    public bool IsLoaded { get; set; }
    public string QualityStatus { get; set; } = "unknown";
    public bool IsStale { get; set; }
    public string PromotionDecision { get; set; } = "unknown";
    public int? Version { get; set; }
    public DateTime? TrainedOn { get; set; }
    public long? TrainingSamples { get; set; }
    public long? ValidationSamples { get; set; }
    public long? FinalTestSamples { get; set; }
    [Obsolete("Legacy compatibility only. The authoritative development set is Validation.")]
    public long? TestSamples { get; set; }
    public string EvaluationSet { get; set; } = "Validation";
    public double? R2 { get; set; }
    public double? Mae { get; set; }
    public double? Rmse { get; set; }
    public double? MedianAbsoluteError { get; set; }
    public double? P90AbsoluteError { get; set; }
    public double? P95AbsoluteError { get; set; }
    public double? MeanBias { get; set; }
    public double? Auc { get; set; }
    public double? AuPrc { get; set; }
    public double? F1 { get; set; }
    public double? Recall { get; set; }
    public double? BrierScore { get; set; }
    public Dictionary<string, double>? PrecisionAtK { get; set; }
    public string GroundTruthStatus { get; set; } = "available";
    public string? DatasetFingerprint { get; set; }
    public DatasetQualitySummaryDTO? DatasetQuality { get; set; }
    public StatisticalEvaluationSummaryDTO? StatisticalEvaluation { get; set; }
}

public class StatisticalEvaluationSummaryDTO
{
    public int Repetitions { get; set; }
    public string StatisticalEvaluationMode { get; set; } = "SINGLE_MODEL_SINGLE_VALIDATION";
    public bool IsStable { get; set; }
    public double MaximumRelativeStandardDeviation { get; set; }
    public Dictionary<string, MetricStatisticsDTO> Metrics { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public class MetricStatisticsDTO
{
    public double Mean { get; set; }
    public double StandardDeviation { get; set; }
    public double ConfidenceInterval95Lower { get; set; }
    public double ConfidenceInterval95Upper { get; set; }
}

public class DatasetQualitySummaryDTO
{
    public long SampleCount { get; set; }
    public double DuplicateRatio { get; set; }
    public double? PositiveLabelRatio { get; set; }
    public int WarningCount { get; set; }
    public int BlockingIssueCount { get; set; }
}