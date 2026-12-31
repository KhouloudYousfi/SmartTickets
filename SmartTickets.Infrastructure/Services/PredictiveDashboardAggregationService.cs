using SmartTickets.ML.DTOs;
using SmartTickets.Core.DTOs.Satisfaction;

namespace SmartTickets.Infrastructure.Services;

/// <summary>
/// Builds all Phase B dashboard aggregates from one in-memory prediction pass.
/// This service never calls either prediction service.
/// </summary>
public sealed class PredictiveDashboardAggregationService
{
    public const int MinimumSampleSize = 5;
    public const int DefaultScatterLimit = 500;

    private static readonly string[] SlaLabels =
        ["Faible", "Modéré", "Élevé", "Critique"];

    private static readonly (NiveauSatisfaction Level, string Label)[] SatisfactionLevels =
    [
        (NiveauSatisfaction.TresSatisfait, "Très satisfait"),
        (NiveauSatisfaction.Satisfait, "Satisfait"),
        (NiveauSatisfaction.Neutre, "Neutre"),
        (NiveauSatisfaction.Insatisfait, "Insatisfait"),
        (NiveauSatisfaction.TresInsatisfait, "Très insatisfait")
    ];

    private static readonly string[] UrgencyLabels =
        ["Échéance passée", "< 1h", "1–2h", "2–4h", "4–8h", "> 8h"];

    private static readonly string[] RiskCombinationLabels =
    [
        "SLA faible/modéré + satisfaction bonne",
        "SLA élevé/critique ou échéance passée + satisfaction bonne",
        "SLA faible/modéré + satisfaction faible",
        "SLA élevé/critique ou échéance passée + satisfaction faible"
    ];

    private readonly int _scatterLimit;

    public PredictiveDashboardAggregationService(int scatterLimit = DefaultScatterLimit)
    {
        if (scatterLimit <= 0)
            throw new ArgumentOutOfRangeException(nameof(scatterLimit));

        _scatterLimit = scatterLimit;
    }

    public PredictiveDashboardAggregationsDTO Aggregate(PredictiveDashboardPredictionPass predictionPass)
    {
        ArgumentNullException.ThrowIfNull(predictionPass);

        var snapshots = predictionPass.Snapshots;
        var populationTotal = predictionPass.PopulationTotal;
        var slaSnapshots = snapshots.Where(snapshot => snapshot.SlaPredictionAvailable).ToList();
        var futureSlaSnapshots = slaSnapshots.Where(snapshot => !snapshot.SlaAlreadyOverdue).ToList();
        var satisfactionSnapshots = snapshots.Where(snapshot => snapshot.SatisfactionPredictionAvailable).ToList();
        var completeSnapshots = snapshots
            .Where(snapshot => snapshot.SlaPredictionAvailable && snapshot.SatisfactionPredictionAvailable)
            .ToList();

        var population = new PredictivePopulationDTO
        {
            TotalOpenTickets = populationTotal,
            FullyAnalyzedTickets = predictionPass.FullyAnalyzedCount,
            SlaPredictionsSucceeded = predictionPass.SlaPredictionsSucceeded,
            SlaPredictionsFailed = predictionPass.SlaPredictionsFailed,
            SlaPredictionsOutOfDomain = predictionPass.SlaPredictionsOutOfDomain,
            SatisfactionPredictionsSucceeded = predictionPass.SatisfactionPredictionsSucceeded,
            SatisfactionPredictionsFailed = predictionPass.SatisfactionPredictionsFailed,
            IncompletePredictionTickets = predictionPass.IncompletePredictionCount,
            SlaCoverage = Percentage(predictionPass.SlaPredictionsSucceeded, populationTotal),
            SatisfactionCoverage = Percentage(predictionPass.SatisfactionPredictionsSucceeded, populationTotal),
            CombinedCoverage = Percentage(predictionPass.FullyAnalyzedCount, populationTotal)
        };

        var kpis = new PredictiveKpisDTO
        {
            TicketsAnalyzed = populationTotal,
            HighOrCriticalSlaRisk = slaSnapshots.Count(IsHighOrCriticalRisk),
            CriticalSlaRisk = slaSnapshots.Count(IsCriticalRisk),
            AlreadyOverdueSlaTickets = slaSnapshots.Count(snapshot => snapshot.SlaAlreadyOverdue),
            AveragePredictedSatisfaction = satisfactionSnapshots.Count == 0
                ? null
                : satisfactionSnapshots.Average(snapshot => snapshot.PredictedSatisfaction!.Value),
            PredictedUnfavorableSatisfaction = satisfactionSnapshots.Count(snapshot =>
                snapshot.PredictedSatisfaction!.Value < SatisfactionBusinessRules.LowSatisfactionThreshold),
            CombinedPredictionCoverage = population.CombinedCoverage
        };

        return new PredictiveDashboardAggregationsDTO
        {
            Population = population,
            Kpis = kpis,
            SlaDistribution = BuildSlaDistribution(futureSlaSnapshots),
            SatisfactionDistribution = BuildSatisfactionDistribution(satisfactionSnapshots),
            AgentRiskAggregations = BuildAgentRisk(slaSnapshots),
            AgentSatisfactionAggregations = BuildAgentSatisfaction(satisfactionSnapshots),
            CategoryRiskAggregations = BuildCategoryRisk(snapshots),
            UrgencyBuckets = BuildUrgencyBuckets(slaSnapshots),
            CategorySatisfactionAggregations = BuildCategorySatisfaction(satisfactionSnapshots),
            DoubleRiskAggregations = BuildDoubleRisk(completeSnapshots),
            RiskCombinations = BuildRiskCombinations(completeSnapshots),
            Scatter = BuildScatter(completeSnapshots)
        };
    }

    private static List<PredictionDistributionDTO> BuildSlaDistribution(
        IReadOnlyCollection<PredictiveTicketSnapshot> snapshots)
    {
        return SlaLabels
            .Select(label =>
            {
                var count = snapshots.Count(snapshot =>
                    snapshot.SlaRiskLevel?.ToString() == ToSlaEnumLabel(label));
                return new PredictionDistributionDTO
                {
                    Label = label,
                    Count = count,
                    Percentage = Percentage(count, snapshots.Count)
                };
            })
            .ToList();
    }

    private static List<PredictionDistributionDTO> BuildSatisfactionDistribution(
        IReadOnlyCollection<PredictiveTicketSnapshot> snapshots)
    {
        return SatisfactionLevels
            .Select(level =>
            {
                var count = snapshots.Count(snapshot =>
                    snapshot.PredictedSatisfactionLevel == level.Level);
                return new PredictionDistributionDTO
                {
                    Label = level.Label,
                    Count = count,
                    Percentage = Percentage(count, snapshots.Count)
                };
            })
            .ToList();
    }

    private static List<AgentRiskAggregationDTO> BuildAgentRisk(
        IReadOnlyCollection<PredictiveTicketSnapshot> snapshots)
    {
        return snapshots
            .GroupBy(snapshot => NormalizeAgent(snapshot.AgentName))
            .Select(group =>
            {
                var futurePredictions = group
                    .Where(snapshot => !snapshot.SlaAlreadyOverdue)
                    .ToList();
                var analyzed = futurePredictions.Count;
                var overdueCount = group.Count(snapshot => snapshot.SlaAlreadyOverdue);
                var riskCount = futurePredictions.Count(IsHighOrCriticalRisk);
                return new AgentRiskAggregationDTO
                {
                    AgentName = group.Key,
                    AnalyzedCount = analyzed,
                    RiskCount = riskCount,
                    AlreadyOverdueCount = overdueCount,
                    RiskRate = PercentageOrNull(riskCount, analyzed),
                    SlaExposureRate = PercentageOrNull(riskCount + overdueCount, group.Count()),
                    CriticalCount = futurePredictions.Count(IsCriticalRisk),
                    IsSmallSample = analyzed < MinimumSampleSize
                };
            })
            .OrderByDescending(item => item.RiskRate.HasValue)
            .ThenByDescending(item => item.RiskRate)
            .ThenByDescending(item => item.RiskCount)
            .ThenBy(item => item.AgentName, StringComparer.Ordinal)
            .ToList();
    }

    private static List<AgentSatisfactionAggregationDTO> BuildAgentSatisfaction(
        IReadOnlyCollection<PredictiveTicketSnapshot> snapshots)
    {
        return snapshots
            .GroupBy(snapshot => NormalizeAgent(snapshot.AgentName))
            .Select(group =>
            {
                var analyzed = group.Count();
                var unfavorable = group.Count(IsUnfavorableSatisfaction);
                return new AgentSatisfactionAggregationDTO
                {
                    AgentName = group.Key,
                    AnalyzedCount = analyzed,
                    UnfavorableCount = unfavorable,
                    UnfavorableRate = Percentage(unfavorable, analyzed),
                    AveragePredictedSatisfaction = group.Average(snapshot =>
                        snapshot.PredictedSatisfaction!.Value),
                    IsSmallSample = analyzed < MinimumSampleSize
                };
            })
            .OrderBy(item => item.AveragePredictedSatisfaction)
            .ThenBy(item => item.AgentName, StringComparer.Ordinal)
            .ToList();
    }

    private static List<CategoryRiskAggregationDTO> BuildCategoryRisk(
        IReadOnlyCollection<PredictiveTicketSnapshot> snapshots)
    {
        return snapshots
            .GroupBy(snapshot => NormalizeCategory(snapshot.CategoryName))
            .Select(group =>
            {
                var slaSnapshots = group.Where(snapshot => snapshot.SlaPredictionAvailable).ToList();
                var futurePredictions = slaSnapshots
                    .Where(snapshot => !snapshot.SlaAlreadyOverdue)
                    .ToList();
                var satisfactionSnapshots = group
                    .Where(snapshot => snapshot.SatisfactionPredictionAvailable)
                    .ToList();
                var overdueCount = slaSnapshots.Count(snapshot => snapshot.SlaAlreadyOverdue);
                var riskCount = futurePredictions.Count(IsHighOrCriticalRisk);
                return new CategoryRiskAggregationDTO
                {
                    CategoryName = group.Key,
                    AnalyzedCount = futurePredictions.Count,
                    SlaRiskCount = riskCount,
                    AlreadyOverdueCount = overdueCount,
                    SlaRiskRate = PercentageOrNull(riskCount, futurePredictions.Count),
                    SlaExposureRate = PercentageOrNull(riskCount + overdueCount, slaSnapshots.Count),
                    CriticalCount = futurePredictions.Count(IsCriticalRisk),
                    AveragePredictedSatisfaction = satisfactionSnapshots.Count == 0
                        ? null
                        : satisfactionSnapshots.Average(snapshot => snapshot.PredictedSatisfaction!.Value),
                    UnfavorableCount = satisfactionSnapshots.Count(IsUnfavorableSatisfaction),
                    IsSmallSample = futurePredictions.Count < MinimumSampleSize
                };
            })
            .OrderByDescending(item => item.SlaRiskRate.HasValue)
            .ThenByDescending(item => item.SlaRiskRate)
            .ThenByDescending(item => item.SlaRiskCount)
            .ThenBy(item => item.CategoryName, StringComparer.Ordinal)
            .ToList();
    }

    private static List<UrgencyBucketDTO> BuildUrgencyBuckets(
        IReadOnlyCollection<PredictiveTicketSnapshot> snapshots)
    {
        var eligible = snapshots
            .Where(IsSlaExposure)
            .Where(snapshot => snapshot.SlaAlreadyOverdue || snapshot.SlaRemainingHours is >= 0)
            .ToList();

        return UrgencyLabels
            .Select(label =>
            {
                var count = eligible.Count(snapshot =>
                    snapshot.SlaAlreadyOverdue
                        ? label == "Déjà dépassé"
                        : GetUrgencyBucket(snapshot.SlaRemainingHours!.Value) == label);
                return new UrgencyBucketDTO
                {
                    Label = label,
                    Count = count,
                    Percentage = Percentage(count, eligible.Count)
                };
            })
            .ToList();
    }

    private static List<CategorySatisfactionAggregationDTO> BuildCategorySatisfaction(
        IReadOnlyCollection<PredictiveTicketSnapshot> snapshots)
    {
        return snapshots
            .GroupBy(snapshot => NormalizeCategory(snapshot.CategoryName))
            .Select(group =>
            {
                var analyzed = group.Count();
                return new CategorySatisfactionAggregationDTO
                {
                    CategoryName = group.Key,
                    AveragePredictedSatisfaction = group.Average(snapshot =>
                        snapshot.PredictedSatisfaction!.Value),
                    AnalyzedCount = analyzed,
                    UnfavorableCount = group.Count(IsUnfavorableSatisfaction),
                    IsSmallSample = analyzed < MinimumSampleSize
                };
            })
            .OrderBy(item => item.AveragePredictedSatisfaction)
            .ThenBy(item => item.CategoryName, StringComparer.Ordinal)
            .ToList();
    }

    private static List<AgentDoubleRiskAggregationDTO> BuildDoubleRisk(
        IReadOnlyCollection<PredictiveTicketSnapshot> snapshots)
    {
        return snapshots
            .GroupBy(snapshot => NormalizeAgent(snapshot.AgentName))
            .Select(group =>
            {
                var doubleRiskCount = group.Count(IsDoubleRisk);
                return new AgentDoubleRiskAggregationDTO
                {
                    AgentName = group.Key,
                    AnalyzedCount = group.Count(),
                    DoubleRiskCount = doubleRiskCount,
                    DoubleRiskRate = Percentage(doubleRiskCount, group.Count()),
                    CriticalCount = group.Count(IsCriticalRisk),
                    IsSmallSample = group.Count() < MinimumSampleSize
                };
            })
            .OrderByDescending(item => item.DoubleRiskRate)
            .ThenByDescending(item => item.DoubleRiskCount)
            .ThenBy(item => item.AgentName, StringComparer.Ordinal)
            .ToList();
    }

    private static List<RiskCombinationDTO> BuildRiskCombinations(
        IReadOnlyCollection<PredictiveTicketSnapshot> snapshots)
    {
        var completeCount = snapshots.Count;
        return RiskCombinationLabels
            .Select((label, index) =>
            {
                var count = snapshots.Count(snapshot => GetRiskCombinationIndex(snapshot) == index);
                return new RiskCombinationDTO
                {
                    Label = label,
                    Count = count,
                    Percentage = Percentage(count, completeCount)
                };
            })
            .ToList();
    }

    private PredictiveScatterDTO BuildScatter(
        IReadOnlyCollection<PredictiveTicketSnapshot> snapshots)
    {
        var ordered = snapshots
            .Where(snapshot => snapshot.SlaRiskScore.HasValue && snapshot.PredictedSatisfaction.HasValue)
            .OrderByDescending(IsDoubleRisk)
            .ThenByDescending(snapshot => snapshot.SlaRiskScore!.Value)
            .ThenBy(snapshot => snapshot.PredictedSatisfaction!.Value)
            .ThenBy(snapshot => snapshot.TicketId)
            .ToList();

        return new PredictiveScatterDTO
        {
            TotalAvailable = ordered.Count,
            ReturnedCount = Math.Min(ordered.Count, _scatterLimit),
            Points = ordered
                .Take(_scatterLimit)
                .Select(snapshot => new PredictiveScatterPointDTO
                {
                    TicketId = snapshot.TicketId,
                    ClientName = snapshot.ClientName,
                    AgentName = NormalizeAgent(snapshot.AgentName),
                    SlaRiskScore = snapshot.SlaRiskScore!.Value,
                    SlaRiskLevel = snapshot.SlaRiskLevel!.Value,
                    PredictedSatisfaction = snapshot.PredictedSatisfaction!.Value,
                    PredictedSatisfactionLevel = snapshot.PredictedSatisfactionLevel!.Value,
                    IsDoubleRisk = IsDoubleRisk(snapshot)
                })
                .ToList()
        };
    }

    private static bool IsHighOrCriticalRisk(PredictiveTicketSnapshot snapshot) =>
        snapshot.SlaRiskLevel is NiveauRisque.Eleve or NiveauRisque.Critique;

    private static bool IsSlaExposure(PredictiveTicketSnapshot snapshot) =>
        snapshot.SlaAlreadyOverdue || IsHighOrCriticalRisk(snapshot);

    private static bool IsCriticalRisk(PredictiveTicketSnapshot snapshot) =>
        snapshot.SlaRiskLevel == NiveauRisque.Critique;

    private static bool IsUnfavorableSatisfaction(PredictiveTicketSnapshot snapshot) =>
        snapshot.PredictedSatisfaction!.Value < SatisfactionBusinessRules.LowSatisfactionThreshold;

    private static bool IsDoubleRisk(PredictiveTicketSnapshot snapshot) =>
        IsSlaExposure(snapshot) && IsUnfavorableSatisfaction(snapshot);

    private static int GetRiskCombinationIndex(PredictiveTicketSnapshot snapshot)
    {
        var highRisk = IsSlaExposure(snapshot);
        var unfavorable = IsUnfavorableSatisfaction(snapshot);
        return (highRisk, unfavorable) switch
        {
            (false, false) => 0,
            (true, false) => 1,
            (false, true) => 2,
            (true, true) => 3
        };
    }

    private static string GetUrgencyBucket(float hours) =>
        hours < 1 ? "< 1h"
        : hours < 2 ? "1–2h"
        : hours < 4 ? "2–4h"
        : hours <= 8 ? "4–8h"
        : "> 8h";

    private static string NormalizeAgent(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "Non assigné" : value;

    private static string NormalizeCategory(string? value) =>
        string.IsNullOrWhiteSpace(value) || value.StartsWith("Catégorie inconnue", StringComparison.OrdinalIgnoreCase)
            ? "Catégorie inconnue"
            : value;

    private static string ToSlaEnumLabel(string label) => label switch
    {
        "Modéré" => "Modere",
        "Élevé" => "Eleve",
        _ => label
    };

    private static double Percentage(int numerator, int denominator) =>
        denominator == 0 ? 0 : Math.Round(numerator * 100d / denominator, 2);

    private static double? PercentageOrNull(int numerator, int denominator) =>
        denominator == 0 ? null : Math.Round(numerator * 100d / denominator, 2);
}
