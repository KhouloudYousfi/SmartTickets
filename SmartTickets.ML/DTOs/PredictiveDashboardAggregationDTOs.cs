using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using System.Text.Json.Serialization;

namespace SmartTickets.ML.DTOs;

public sealed class PredictiveTicketSnapshot
{
    public int TicketId { get; init; }
    public string Title { get; init; } = string.Empty;
    public int ClientId { get; init; }
    public string ClientName { get; init; } = string.Empty;
    public int? AgentId { get; init; }
    public string AgentName { get; init; } = string.Empty;
    public int CategoryId { get; init; }
    public string CategoryName { get; init; } = string.Empty;
    public TicketPriority Priority { get; init; }
    public DateTime CreatedAt { get; init; }
    public bool SlaPredictionAvailable { get; init; }
    public bool SlaAlreadyOverdue { get; init; }
    public bool SlaOutOfDomain { get; init; }
    public float? SlaRiskScore { get; init; }
    public NiveauRisque? SlaRiskLevel { get; init; }
    public float? SlaRemainingHours { get; init; }
    public bool SatisfactionPredictionAvailable { get; init; }
    public float? PredictedSatisfaction { get; init; }
    public NiveauSatisfaction? PredictedSatisfactionLevel { get; init; }
    public bool TopsisEligible { get; init; }
    public PredictionCompleteness PredictionCompleteness { get; init; }
    [JsonIgnore]
    public DateTime? PredictionAsOfUtc { get; init; }
    [JsonIgnore]
    public string? SlaModelGenerationId { get; init; }
    [JsonIgnore]
    public int? SlaModelVersion { get; init; }
    [JsonIgnore]
    public string? SlaModelArtifactHash { get; init; }
    [JsonIgnore]
    public string? SlaModelMetadataHash { get; init; }
    [JsonIgnore]
    public string? SatisfactionModelGenerationId { get; init; }
    [JsonIgnore]
    public int? SatisfactionModelVersion { get; init; }
    [JsonIgnore]
    public string? SatisfactionModelArtifactHash { get; init; }
    [JsonIgnore]
    public string? SatisfactionModelMetadataHash { get; init; }
}

public enum PredictionCompleteness
{
    Unavailable,
    Partial,
    Complete
}

public sealed class PredictiveDashboardAggregationsDTO
{
    public PredictivePopulationDTO Population { get; init; } = new();
    public PredictiveKpisDTO Kpis { get; init; } = new();
    public List<PredictionDistributionDTO> SlaDistribution { get; init; } = new();
    public List<PredictionDistributionDTO> SatisfactionDistribution { get; init; } = new();
    public List<AgentRiskAggregationDTO> AgentRiskAggregations { get; init; } = new();
    public List<AgentSatisfactionAggregationDTO> AgentSatisfactionAggregations { get; init; } = new();
    public List<CategoryRiskAggregationDTO> CategoryRiskAggregations { get; init; } = new();
    public List<UrgencyBucketDTO> UrgencyBuckets { get; init; } = new();
    public List<CategorySatisfactionAggregationDTO> CategorySatisfactionAggregations { get; init; } = new();
    public List<AgentDoubleRiskAggregationDTO> DoubleRiskAggregations { get; init; } = new();
    public List<RiskCombinationDTO> RiskCombinations { get; init; } = new();
    public PredictiveScatterDTO Scatter { get; init; } = new();
}

public sealed class PredictionDistributionDTO
{
    public string Label { get; init; } = string.Empty;
    public int Count { get; init; }
    public double Percentage { get; init; }
}

public sealed class AgentRiskAggregationDTO
{
    public string AgentName { get; init; } = string.Empty;
    public int AnalyzedCount { get; init; }
    public int RiskCount { get; init; }
    public int AlreadyOverdueCount { get; init; }
    public double? RiskRate { get; init; }
    public double? SlaExposureRate { get; init; }
    public int CriticalCount { get; init; }
    public bool IsSmallSample { get; init; }
}

public sealed class AgentSatisfactionAggregationDTO
{
    public string AgentName { get; init; } = string.Empty;
    public int AnalyzedCount { get; init; }
    public int UnfavorableCount { get; init; }
    public double UnfavorableRate { get; init; }
    public double? AveragePredictedSatisfaction { get; init; }
    public bool IsSmallSample { get; init; }
}

public sealed class CategoryRiskAggregationDTO
{
    public string CategoryName { get; init; } = string.Empty;
    public int AnalyzedCount { get; init; }
    public int SlaRiskCount { get; init; }
    public int AlreadyOverdueCount { get; init; }
    public double? SlaRiskRate { get; init; }
    public double? SlaExposureRate { get; init; }
    public int CriticalCount { get; init; }
    public double? AveragePredictedSatisfaction { get; init; }
    public int UnfavorableCount { get; init; }
    public bool IsSmallSample { get; init; }
}

public sealed class UrgencyBucketDTO
{
    public string Label { get; init; } = string.Empty;
    public int Count { get; init; }
    public double Percentage { get; init; }
}

public sealed class CategorySatisfactionAggregationDTO
{
    public string CategoryName { get; init; } = string.Empty;
    public double AveragePredictedSatisfaction { get; init; }
    public int AnalyzedCount { get; init; }
    public int UnfavorableCount { get; init; }
    public bool IsSmallSample { get; init; }
}

public sealed class AgentDoubleRiskAggregationDTO
{
    public string AgentName { get; init; } = string.Empty;
    public int AnalyzedCount { get; init; }
    public int DoubleRiskCount { get; init; }
    public double DoubleRiskRate { get; init; }
    public int CriticalCount { get; init; }
    public bool IsSmallSample { get; init; }
}

public sealed class RiskCombinationDTO
{
    public string Label { get; init; } = string.Empty;
    public int Count { get; init; }
    public double Percentage { get; init; }
}

public sealed class PredictiveScatterDTO
{
    public int TotalAvailable { get; init; }
    public int ReturnedCount { get; init; }
    public List<PredictiveScatterPointDTO> Points { get; init; } = new();
}

public sealed class PredictiveScatterPointDTO
{
    public int TicketId { get; init; }
    public string ClientName { get; init; } = string.Empty;
    public string AgentName { get; init; } = string.Empty;
    public float SlaRiskScore { get; init; }
    public NiveauRisque SlaRiskLevel { get; init; }
    public float PredictedSatisfaction { get; init; }
    public NiveauSatisfaction PredictedSatisfactionLevel { get; init; }
    public bool IsDoubleRisk { get; init; }
}
