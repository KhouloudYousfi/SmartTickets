using Microsoft.EntityFrameworkCore;
using SmartTickets.Core.DTOs.Satisfaction;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Core.DTOs.Report;
using SmartTickets.Infrastructure.Data;
using SmartTickets.ML.DTOs;
using SmartTickets.ML.Exceptions;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Utilities;

namespace SmartTickets.Infrastructure.Services;

public sealed class ReportPredictiveAggregationService
{
    private readonly AppDbContext _db;
    private readonly ISlaPredictionService _slaService;
    private readonly ISatisfactionPredictionService _satisfactionService;
    private readonly IModelProvider _modelProvider;

    public ReportPredictiveAggregationService(
        AppDbContext db,
        ISlaPredictionService slaService,
        ISatisfactionPredictionService satisfactionService,
        IModelProvider modelProvider)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _slaService = slaService ?? throw new ArgumentNullException(nameof(slaService));
        _satisfactionService = satisfactionService ?? throw new ArgumentNullException(nameof(satisfactionService));
        _modelProvider = modelProvider ?? throw new ArgumentNullException(nameof(modelProvider));
    }

    public async Task<ReportPredictiveAggregationResult> AggregateAsync(
        DateTime predictiveAsOf,
        ReportRequestDto? request = null,
        CancellationToken cancellationToken = default)
    {
        var tickets = await _db.Tickets
            .AsNoTracking()
            .Where(ticket =>
                ticket.Statut == TicketStatus.Ouvert &&
                ticket.DateCreation <= predictiveAsOf &&
                (request == null || request.Priority == null || request.Priority.Length == 0 || request.Priority.Contains(ticket.Priorite)) &&
                (request == null || request.Category == null || request.Category.Length == 0 || request.Category.Contains((TicketCategory)ticket.CategorieId)) &&
                (request == null || !request.AgentId.HasValue || ticket.AgentPrincipalId == request.AgentId.Value))
            .Include(ticket => ticket.Client)
            .Include(ticket => ticket.AgentPrincipal)
            .Include(ticket => ticket.Intervention)
            .Include(ticket => ticket.Collaborateurs)
            .AsSplitQuery()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var slaSucceeded = 0;
        var slaFailed = 0;
        var slaOutOfDomain = 0;
        var slaRiskCount = 0;
        var slaCriticalRiskCount = 0;
        var slaPopulationEligible = 0;
        var slaAlreadyOverdueCount = 0;
        var slaMissingThresholdCount = 0;
        var slaZeroThresholdCount = 0;
        var slaNegativeThresholdCount = 0;
        var slaDistribution = CreateSlaDistribution();
        var satisfactionSucceeded = 0;
        var satisfactionFailed = 0;
        var unfavorableCount = 0;
        var predictedScoreTotal = 0d;
        var satisfactionDistribution = CreateSatisfactionDistribution();
        var snapshots = new List<ReportPredictionSnapshot>();

        foreach (var ticket in tickets)
        {
            var threshold = ticket.Client?.MaxHeuresTraitementTicket;
            var slaTarget = threshold is > 0m
                ? FeatureCalculator.GetSlaDeadline(ticket.DateCreation, threshold.Value)
                : ticket.DateCreation;
            var isMissingThreshold = !threshold.HasValue;
            var isZeroThreshold = threshold is decimal zero && zero == 0m;
            var isNegativeThreshold = threshold is decimal negative && negative < 0m;
            var isAlreadyOverdue = threshold.HasValue && threshold.Value > 0m
                && FeatureCalculator.IsAlreadyOverdue(predictiveAsOf, slaTarget);
            var isSlaEligible = !isMissingThreshold &&
                !isZeroThreshold &&
                !isNegativeThreshold &&
                !isAlreadyOverdue;

            if (isMissingThreshold)
                slaMissingThresholdCount++;
            else if (isZeroThreshold)
                slaZeroThresholdCount++;
            else if (isNegativeThreshold)
                slaNegativeThresholdCount++;
            else if (isAlreadyOverdue)
                slaAlreadyOverdueCount++;
            else
                slaPopulationEligible++;

            SlaPredictionResponse? slaPrediction = null;
            var hasValidFutureSlaPrediction = false;
            SatisfactionPredictionResponse? satisfactionPrediction = null;
            if (isSlaEligible)
            {
                try
                {
                    slaPrediction = await _slaService
                        .PredictAtAsync(ticket, predictiveAsOf)
                        .ConfigureAwait(false);

                    if (slaPrediction?.NiveauRisque is { } riskLevel
                        && IsValidFutureSlaPrediction(slaPrediction))
                    {
                        hasValidFutureSlaPrediction = true;
                        slaSucceeded++;
                        slaDistribution[riskLevel.ToString()]++;
                        if (slaPrediction.SlaDepassePredite)
                        {
                            slaRiskCount++;
                            if (riskLevel == NiveauRisque.Critique)
                                slaCriticalRiskCount++;
                        }
                    }
                    else
                    {
                        if (string.Equals(
                            slaPrediction?.StatutPrediction,
                            SlaPredictionStatuses.OutOfDomain,
                            StringComparison.Ordinal))
                        {
                            slaOutOfDomain++;
                        }
                        else
                        {
                            slaFailed++;
                        }
                    }
                }
                catch (Exception exception) when (IsPredictionFailure(exception))
                {
                    slaFailed++;
                }
            }

            try
            {
                satisfactionPrediction = cancellationToken.CanBeCanceled
                    ? await _satisfactionService
                        .PredictAtAsync(ticket, predictiveAsOf, cancellationToken)
                        .ConfigureAwait(false)
                    : await _satisfactionService
                        .PredictAtAsync(ticket, predictiveAsOf)
                        .ConfigureAwait(false);

                if (satisfactionPrediction is null)
                {
                    satisfactionFailed++;
                }
                else
                {
                    satisfactionSucceeded++;
                    predictedScoreTotal += satisfactionPrediction.NotePredite;
                    var level = satisfactionPrediction.Niveau.ToString();
                    satisfactionDistribution[level]++;
                    if (satisfactionPrediction.NotePredite < SatisfactionBusinessRules.LowSatisfactionThreshold)
                        unfavorableCount++;
                }
            }
            catch (Exception exception) when (IsPredictionFailure(exception))
            {
                satisfactionFailed++;
            }

            snapshots.Add(new ReportPredictionSnapshot
            {
                TicketId = ticket.Id,
                Title = ticket.Titre,
                ClientLabel = ticket.Client?.RaisonSociale ?? $"Client_{ticket.ClientId}",
                CategoryId = ticket.CategorieId,
                CategoryLabel = Enum.IsDefined(typeof(TicketCategory), ticket.CategorieId)
                    ? ((TicketCategory)ticket.CategorieId).ToString()
                    : $"Category_{ticket.CategorieId}",
                AgentId = ticket.AgentPrincipalId,
                AgentLabel = ticket.AgentPrincipal is null
                    ? "Unassigned"
                    : $"{ticket.AgentPrincipal.Prenom} {ticket.AgentPrincipal.Nom}",
                Priority = ticket.Priorite.ToString(),
                SlaTarget = slaTarget,
                SlaAlreadyOverdue = isAlreadyOverdue,
                SlaEligible = isSlaEligible,
                SlaProbability = hasValidFutureSlaPrediction
                    ? slaPrediction!.ProbabiliteDepassement
                    : null,
                SlaRiskLevel = hasValidFutureSlaPrediction
                    ? slaPrediction!.NiveauRisque.ToString()
                    : null,
                SlaPredictedBreach = hasValidFutureSlaPrediction
                    ? slaPrediction!.SlaDepassePredite
                    : null,
                SatisfactionScore = satisfactionPrediction?.NotePredite,
                PredictionAsOfUtc = predictiveAsOf,
                SlaModelGenerationId = slaPrediction?.ModelGenerationId,
                SlaModelVersion = slaPrediction?.ModelVersion,
                SlaModelArtifactHash = slaPrediction?.ModelArtifactHash,
                SlaModelMetadataHash = slaPrediction?.ModelMetadataHash,
                SatisfactionModelGenerationId = satisfactionPrediction?.ModelGenerationId,
                SatisfactionModelVersion = satisfactionPrediction?.ModelVersion,
                SatisfactionModelArtifactHash = satisfactionPrediction?.ModelArtifactHash,
                SatisfactionModelMetadataHash = satisfactionPrediction?.ModelMetadataHash
            });
        }

        var slaModelVersion = ResolveModelVersion(
            "SlaRisk",
            snapshots
                .Where(snapshot => snapshot.SlaProbability.HasValue)
                .Select(snapshot => (
                    snapshot.SlaModelGenerationId,
                    snapshot.SlaModelVersion,
                    snapshot.SlaModelArtifactHash,
                    snapshot.SlaModelMetadataHash)),
            () => _modelProvider.GetMetadata("SlaRisk")?.Version.ToString());
        var satisfactionModelVersion = ResolveModelVersion(
            "Satisfaction",
            snapshots
                .Where(snapshot => snapshot.SatisfactionScore.HasValue)
                .Select(snapshot => (
                    snapshot.SatisfactionModelGenerationId,
                    snapshot.SatisfactionModelVersion,
                    snapshot.SatisfactionModelArtifactHash,
                    snapshot.SatisfactionModelMetadataHash)),
            () => _modelProvider.GetMetadata("Satisfaction")?.Version.ToString());

        return new ReportPredictiveAggregationResult
        {
            CandidateTickets = tickets,
            PopulationTotal = tickets.Count,
            PopulationEligible = tickets.Count(ticket => ticket.DateCreation <= predictiveAsOf),
            SlaPopulationEligible = slaPopulationEligible,
            SlaAlreadyOverdueCount = slaAlreadyOverdueCount,
            SlaPredictionsOutOfDomain = slaOutOfDomain,
            SlaMissingThresholdCount = slaMissingThresholdCount,
            SlaZeroThresholdCount = slaZeroThresholdCount,
            SlaNegativeThresholdCount = slaNegativeThresholdCount,
            SlaPredictionsSucceeded = slaSucceeded,
            SlaPredictionsFailed = slaFailed,
            SlaRiskCount = slaRiskCount,
            SlaCriticalRiskCount = slaCriticalRiskCount,
            SlaRiskDistribution = slaDistribution,
            SatisfactionPredictionsSucceeded = satisfactionSucceeded,
            SatisfactionPredictionsFailed = satisfactionFailed,
            SatisfactionPredictedScoreTotal = predictedScoreTotal,
            SatisfactionUnfavorableCount = unfavorableCount,
            SatisfactionDistribution = satisfactionDistribution,
            Snapshots = snapshots,
            PredictiveAsOf = predictiveAsOf,
            SlaModelVersion = slaModelVersion,
            SatisfactionModelVersion = satisfactionModelVersion
        };
    }

    private static Dictionary<string, int> CreateSlaDistribution() =>
        new(StringComparer.Ordinal)
        {
            ["Faible"] = 0,
            ["Modere"] = 0,
            ["Eleve"] = 0,
            ["Critique"] = 0
        };

    private static Dictionary<string, int> CreateSatisfactionDistribution() =>
        new(StringComparer.Ordinal)
        {
            ["TresInsatisfait"] = 0,
            ["Insatisfait"] = 0,
            ["Neutre"] = 0,
            ["Satisfait"] = 0,
            ["TresSatisfait"] = 0
        };

    private static bool IsValidFutureSlaPrediction(SlaPredictionResponse? prediction) =>
        prediction?.StatutPrediction == SlaPredictionStatuses.FutureBreachRisk &&
        prediction.ProbabiliteDepassement is float probability &&
        prediction.NiveauRisque.HasValue &&
        float.IsFinite(probability) &&
        probability is >= 0f and <= 1f;

    private static bool IsPredictionFailure(Exception exception) =>
        exception is MlPredictionException
            or MlModelNotFoundException
            or PredictionNotApplicableException
            or MlFeatureSchemaMismatchException;

    private static string? ResolveModelVersion(
        string modelName,
        IEnumerable<(string? GenerationId, int? Version, string? ArtifactHash, string? MetadataHash)> predictions,
        Func<string?> fallbackVersion)
    {
        var identities = predictions.ToArray();
        if (identities.Length == 0
            || identities.All(identity =>
                identity.GenerationId is null
                && identity.Version is null
                && identity.ArtifactHash is null
                && identity.MetadataHash is null))
        {
            return fallbackVersion();
        }

        if (identities.Any(identity =>
                string.IsNullOrWhiteSpace(identity.GenerationId)
                || !identity.Version.HasValue
                || string.IsNullOrWhiteSpace(identity.ArtifactHash)
                || string.IsNullOrWhiteSpace(identity.MetadataHash))
            || identities.Distinct().Count() != 1)
        {
            throw new MlPredictionException(
                modelName,
                "La génération du modèle a changé pendant l'agrégation; les résultats ne peuvent pas être regroupés.");
        }

        return identities[0].Version!.Value.ToString();
    }

}

public sealed class ReportPredictiveAggregationResult
{
    public IReadOnlyCollection<Ticket>? CandidateTickets { get; init; }
    public int PopulationTotal { get; init; }
    public int PopulationEligible { get; init; }
    public int SlaPopulationEligible { get; init; }
    public int SlaAlreadyOverdueCount { get; init; }
    public int SlaPredictionsOutOfDomain { get; init; }
    public int SlaMissingThresholdCount { get; init; }
    public int SlaZeroThresholdCount { get; init; }
    public int SlaNegativeThresholdCount { get; init; }
    public int SlaPredictionsSucceeded { get; init; }
    public int SlaPredictionsFailed { get; init; }
    public int SlaRiskCount { get; init; }
    public int SlaCriticalRiskCount { get; init; }
    public Dictionary<string, int> SlaRiskDistribution { get; init; } = new(StringComparer.Ordinal);
    public int SatisfactionPredictionsSucceeded { get; init; }
    public int SatisfactionPredictionsFailed { get; init; }
    public double SatisfactionPredictedScoreTotal { get; init; }
    public int SatisfactionUnfavorableCount { get; init; }
    public Dictionary<string, int> SatisfactionDistribution { get; init; } = new(StringComparer.Ordinal);
    public DateTime PredictiveAsOf { get; init; }
    public string? SlaModelVersion { get; init; }
    public string? SatisfactionModelVersion { get; init; }
    public List<ReportPredictionSnapshot> Snapshots { get; init; } = new();
}

public sealed class ReportPredictionSnapshot
{
    public int TicketId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string ClientLabel { get; init; } = string.Empty;
    public int CategoryId { get; init; }
    public string CategoryLabel { get; init; } = string.Empty;
    public int? AgentId { get; init; }
    public string AgentLabel { get; init; } = string.Empty;
    public string Priority { get; init; } = string.Empty;
    public DateTime SlaTarget { get; init; }
    public bool SlaAlreadyOverdue { get; init; }
    public bool SlaEligible { get; init; }
    public float? SlaProbability { get; init; }
    public bool? SlaPredictedBreach { get; init; }
    public string? SlaRiskLevel { get; init; }
    public float? SatisfactionScore { get; init; }
    public DateTime? PredictionAsOfUtc { get; init; }
    public string? SlaModelGenerationId { get; init; }
    public int? SlaModelVersion { get; init; }
    public string? SlaModelArtifactHash { get; init; }
    public string? SlaModelMetadataHash { get; init; }
    public string? SatisfactionModelGenerationId { get; init; }
    public int? SatisfactionModelVersion { get; init; }
    public string? SatisfactionModelArtifactHash { get; init; }
    public string? SatisfactionModelMetadataHash { get; init; }
}
