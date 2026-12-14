using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Caching.Memory;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Infrastructure.Data;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.DTOs;
using SmartTickets.ML.Exceptions;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Ranking.DTOs;
using SmartTickets.ML.Ranking.Services;

namespace SmartTickets.Infrastructure.Services;

/// <summary>
/// Executes the single prediction pass used by the predictive dashboard.
/// The returned snapshots are request-scoped and are never persisted.
/// </summary>
public sealed class PredictiveDashboardService
{
    private static readonly SemaphoreSlim DashboardBuildGate = new(1, 1);

    private readonly AppDbContext _db;
    private readonly ISlaPredictionService _slaService;
    private readonly ISatisfactionPredictionService _satisfactionService;
    private readonly PredictiveDashboardAggregationService _aggregationService;
    private readonly ITopsisRankingService _rankingService;
    private readonly IModelProvider _modelProvider;
    private readonly ILogger<PredictiveDashboardService> _logger;
    private readonly IMemoryCache? _cache;

    public PredictiveDashboardService(
        AppDbContext db,
        ISlaPredictionService slaService,
        ISatisfactionPredictionService satisfactionService,
        PredictiveDashboardAggregationService aggregationService,
        ITopsisRankingService rankingService,
        IModelProvider modelProvider,
        ILogger<PredictiveDashboardService> logger,
        IMemoryCache? cache = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _slaService = slaService ?? throw new ArgumentNullException(nameof(slaService));
        _satisfactionService = satisfactionService ?? throw new ArgumentNullException(nameof(satisfactionService));
        _aggregationService = aggregationService ?? throw new ArgumentNullException(nameof(aggregationService));
        _rankingService = rankingService ?? throw new ArgumentNullException(nameof(rankingService));
        _modelProvider = modelProvider ?? throw new ArgumentNullException(nameof(modelProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _cache = cache;
    }

    public async Task<DashboardPredictifDTO> BuildDashboardAsync(
        CancellationToken cancellationToken = default)
    {
        var asOfUtc = DateTime.UtcNow;
        var cacheKey = BuildCacheKey(
            GetDatabaseIdentity(),
            DashboardCacheVersion.Current(_db).ToString(System.Globalization.CultureInfo.InvariantCulture),
            BuildModelIdentityFingerprint(),
            "predictive-dashboard:current-open:v2");
        if (_cache is not null &&
            _cache.TryGetValue(cacheKey, out DashboardPredictifDTO? cachedDashboard) &&
            cachedDashboard is not null)
        {
            return cachedDashboard;
        }

        await DashboardBuildGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_cache is not null &&
                _cache.TryGetValue(cacheKey, out cachedDashboard) &&
                cachedDashboard is not null)
            {
                return cachedDashboard;
            }

            var cacheContext = await CaptureCacheContextAsync(asOfUtc, cancellationToken)
                .ConfigureAwait(false);
            var dashboard = await BuildDashboardUncachedAsync(
                cacheContext.OpenTickets,
                asOfUtc,
                cancellationToken).ConfigureAwait(false);
            _cache?.Set(cacheKey, dashboard, new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = CacheInterval,
                Size = 1
            });
            return dashboard;
        }
        finally
        {
            DashboardBuildGate.Release();
        }
    }

    private static readonly TimeSpan CacheInterval = TimeSpan.FromSeconds(5);

    internal static string BuildCacheKey(
        string databaseIdentity,
        string dataVersion,
        string modelIdentityFingerprint,
        string requestScope)
    {
        var material = JsonSerializer.Serialize(new
        {
            databaseIdentity,
            dataVersion,
            modelIdentityFingerprint,
            requestScope
        });
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material)));
        return $"predictive-dashboard:v5:{hash}";
    }

    private async Task<DashboardCacheContext> CaptureCacheContextAsync(
        DateTime asOfUtc,
        CancellationToken cancellationToken)
    {
        var openTickets = await _db.Tickets
            .AsNoTracking()
            .Where(ticket =>
                ticket.Statut == TicketStatus.Ouvert &&
                ticket.DateCreation <= asOfUtc)
            .AsSplitQuery()
            .Include(ticket => ticket.Client)
            .Include(ticket => ticket.AgentPrincipal)
            .Include(ticket => ticket.Intervention)
            .Include(ticket => ticket.Collaborateurs)
            .OrderBy(ticket => ticket.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return new DashboardCacheContext(openTickets);
    }

    private string GetDatabaseIdentity()
    {
        if (!_db.Database.IsRelational())
        {
            return _db.Database.ProviderName ?? "non-relational";
        }

        var connection = _db.Database.GetDbConnection();
        return $"{connection.DataSource}|{connection.Database}";
    }

    private string BuildModelIdentityFingerprint()
    {
        var modelIdentities = new[] { "SlaRisk", "Satisfaction" }
            .Select(modelName =>
            {
                var metadata = _modelProvider.GetMetadata(modelName);
                return metadata is null
                    ? new DashboardModelFingerprint(modelName, null, null, null, null, null)
                    : new DashboardModelFingerprint(
                        modelName,
                        metadata.Version,
                        metadata.FileHashSha256,
                        metadata.MetadataSHA256,
                        metadata.FeatureSchemaVersion,
                        metadata.ModelInputContractHash);
            })
            .ToArray();

        return Convert.ToHexString(SHA256.HashData(
            JsonSerializer.SerializeToUtf8Bytes(modelIdentities)));
    }

    private async Task<DashboardPredictifDTO> BuildDashboardUncachedAsync(
        IReadOnlyList<Ticket> openTickets,
        DateTime asOfUtc,
        CancellationToken cancellationToken)
    {
        var predictionPass = await CapturePredictionPassAsync(openTickets, asOfUtc, cancellationToken)
            .ConfigureAwait(false);
        var aggregates = _aggregationService.Aggregate(predictionPass);
        var rankingSummary = await _rankingService
            .RankWithSummaryAsync(predictionPass.Tickets, predictionPass.Snapshots, topN: 10, asOfUtc, cancellationToken)
            .ConfigureAwait(false);

        return new DashboardPredictifDTO
        {
            Population = aggregates.Population,
            Kpis = aggregates.Kpis,
            SlaDistribution = aggregates.SlaDistribution,
            SatisfactionDistribution = aggregates.SatisfactionDistribution,
            AgentRiskAggregations = aggregates.AgentRiskAggregations,
            AgentSatisfactionAggregations = aggregates.AgentSatisfactionAggregations,
            CategoryRiskAggregations = aggregates.CategoryRiskAggregations,
            UrgencyBuckets = aggregates.UrgencyBuckets,
            CategorySatisfactionAggregations = aggregates.CategorySatisfactionAggregations,
            DoubleRiskAggregations = aggregates.DoubleRiskAggregations,
            RiskCombinations = aggregates.RiskCombinations,
            Scatter = aggregates.Scatter,
            TopSlaTickets = BuildTopSlaTickets(predictionPass.Snapshots),
            TopSatisfactionTickets = BuildTopSatisfactionTickets(predictionPass.Snapshots),
            TicketsOuverts = predictionPass.PopulationTotal,
            TicketsRisqueSlaEleve = aggregates.Kpis.HighOrCriticalSlaRisk,
            SatisfactionMoyennePredite = aggregates.Kpis.AveragePredictedSatisfaction is { } average
                ? (float)average
                : null,
            TopPrioritaires = rankingSummary.Rankings.ToList(),
            TopPrioritairesNonClasses = rankingSummary.UnrankedTickets.ToList(),
            ModelMetrics = BuildModelMetrics(),
            TicketsAnalysesPourSla = predictionPass.SlaPredictionsSucceeded,
            CouvertureSla = aggregates.Population.SlaCoverage / 100d,
            EchantillonSlaTronque = predictionPass.SlaPredictionsFailed > 0,
            GeneratedAt = asOfUtc
        };
    }

    internal static List<PredictiveSlaTicketDTO> BuildTopSlaTickets(
        IReadOnlyCollection<PredictiveTicketSnapshot> snapshots) =>
        snapshots
            .Where(snapshot =>
                snapshot.SlaPredictionAvailable
                && (snapshot.SlaAlreadyOverdue
                    || snapshot.SlaRiskScore.HasValue && snapshot.SlaRiskLevel.HasValue))
            .OrderByDescending(snapshot => snapshot.SlaAlreadyOverdue)
            .ThenByDescending(snapshot => snapshot.SlaRiskScore ?? 0f)
            .ThenBy(snapshot => snapshot.SlaRemainingHours ?? float.MaxValue)
            .ThenBy(snapshot => snapshot.TicketId)
            .Take(10)
            .Select((snapshot, index) => new PredictiveSlaTicketDTO
            {
                TicketId = snapshot.TicketId,
                TitreTicket = snapshot.Title,
                NomClient = snapshot.ClientName,
                Categorie = snapshot.CategoryName,
                RisqueSla = snapshot.SlaRiskScore,
                NiveauRisque = snapshot.SlaRiskLevel,
                SlaAlreadyOverdue = snapshot.SlaAlreadyOverdue,
                Rank = index + 1
            })
            .ToList();

    internal static List<PredictiveSatisfactionTicketDTO> BuildTopSatisfactionTickets(
        IReadOnlyCollection<PredictiveTicketSnapshot> snapshots) =>
        snapshots
            .Where(snapshot =>
                snapshot.SatisfactionPredictionAvailable
                && snapshot.PredictedSatisfaction.HasValue
                && snapshot.PredictedSatisfactionLevel.HasValue)
            .OrderBy(snapshot => snapshot.PredictedSatisfaction!.Value)
            .ThenBy(snapshot => snapshot.TicketId)
            .Take(10)
            .Select((snapshot, index) => new PredictiveSatisfactionTicketDTO
            {
                TicketId = snapshot.TicketId,
                TitreTicket = snapshot.Title,
                NomClient = snapshot.ClientName,
                Categorie = snapshot.CategoryName,
                SatisfactionPredite = snapshot.PredictedSatisfaction!.Value,
                NiveauSatisfaction = snapshot.PredictedSatisfactionLevel!.Value,
                Rank = index + 1
            })
            .ToList();

    private ModelMetricsDTO BuildModelMetrics()
    {
        var metrics = new ModelMetricsDTO
        {
            SlaModelLoaded = _modelProvider.IsModelAvailable("SlaRisk"),
            SatisfactionModelLoaded = _modelProvider.IsModelAvailable("Satisfaction"),
            TotalPredictions = 0
        };

        var trainedDates = new[] { "SlaRisk", "Satisfaction" }
            .Select(model => _modelProvider.GetMetadata(model)?.TrainedOn)
            .Where(date => date.HasValue)
            .Select(date => date!.Value)
            .ToList();
        metrics.LastTrainingDate = trainedDates.Count == 0 ? null : trainedDates.Max();

        foreach (var modelName in new[] { "SlaRisk", "Satisfaction" })
        {
            var metadata = _modelProvider.GetMetadata(modelName);
            var report = metadata?.Report;
            var quality = report?.DatasetQuality;
            var qualityStatus = quality is null
                ? "unknown"
                : quality.BlockingIssues.Count > 0
                    ? "blocked"
                    : quality.Warnings.Count > 0 ? "warning" : "ready";

#pragma warning disable CS0618
            metrics.Models[modelName] = new ModelTrainingSummaryDTO
            {
                IsLoaded = _modelProvider.IsModelAvailable(modelName),
                QualityStatus = qualityStatus,
                IsStale = false,
                PromotionDecision = metadata?.ProductionPromotionStatus.ToLowerInvariant() ?? "unknown",
                Version = metadata?.Version,
                TrainedOn = metadata?.TrainedOn ?? report?.GeneratedAt,
                TrainingSamples = report?.TrainSamples,
                ValidationSamples = report?.ValidationSamples > 0 ? report.ValidationSamples : 0,
                FinalTestSamples = report?.FinalTestSamples > 0 ? report.FinalTestSamples : 0,
                TestSamples = report?.ValidationSamples > 0 ? report.ValidationSamples : null,
                EvaluationSet = string.IsNullOrWhiteSpace(report?.EvaluationSet)
                    ? "Validation"
                    : report.EvaluationSet,
                BrierScore = report?.BinaryMetrics?.BrierScore,
                AuPrc = report?.BinaryMetrics?.AreaUnderPrecisionRecallCurve,
                Auc = report?.BinaryMetrics?.AreaUnderRocCurve,
                F1 = report?.BinaryMetrics?.F1Score,
                Recall = report?.BinaryMetrics?.PositiveRecall,
                GroundTruthStatus = "available",
                StatisticalEvaluation = report?.StatisticalEvaluation is null
                    ? null
                    : new StatisticalEvaluationSummaryDTO
                    {
                        Repetitions = report.StatisticalEvaluation.Repetitions,
                        StatisticalEvaluationMode = report.StatisticalEvaluation.StatisticalEvaluationMode,
                        IsStable = report.StatisticalEvaluation.IsStable,
                        MaximumRelativeStandardDeviation =
                            report.StatisticalEvaluation.MaximumRelativeStandardDeviation,
                        Metrics = report.StatisticalEvaluation.Metrics.ToDictionary(
                            entry => entry.Key,
                            entry => new MetricStatisticsDTO
                            {
                                Mean = entry.Value.Mean,
                                StandardDeviation = entry.Value.StandardDeviation,
                                ConfidenceInterval95Lower = entry.Value.ConfidenceInterval95Lower,
                                ConfidenceInterval95Upper = entry.Value.ConfidenceInterval95Upper
                            },
                            StringComparer.OrdinalIgnoreCase)
                    }
            };
#pragma warning restore CS0618
        }

        return metrics;
    }

    /// <summary>
    /// Loads the current open-ticket population and evaluates each model once per ticket.
    /// </summary>
    public async Task<PredictiveDashboardPredictionPass> CapturePredictionPassAsync(
        DateTime asOfUtc,
        CancellationToken cancellationToken = default)
    {
        var tickets = await _db.Tickets
            .AsNoTracking()
            .Where(ticket =>
                ticket.Statut == Core.Enums.TicketStatus.Ouvert &&
                ticket.DateCreation <= asOfUtc)
            .AsSplitQuery()
            .Include(ticket => ticket.Client)
            .Include(ticket => ticket.AgentPrincipal)
            .Include(ticket => ticket.Intervention)
            .Include(ticket => ticket.Collaborateurs)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return await CapturePredictionPassAsync(tickets, asOfUtc, cancellationToken).ConfigureAwait(false);
    }

    private async Task<PredictiveDashboardPredictionPass> CapturePredictionPassAsync(
        IReadOnlyList<Ticket> tickets,
        DateTime asOfUtc,
        CancellationToken cancellationToken = default)
    {
        var snapshots = new List<PredictiveTicketSnapshot>(tickets.Count);
        var slaSucceeded = 0;
        var slaOutOfDomain = 0;
        var satisfactionSucceeded = 0;

        foreach (var ticket in tickets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SlaPredictionResponse? slaPrediction = null;
            try
            {
                slaPrediction = await _slaService
                    .PredictAtAsync(ticket, asOfUtc)
                    .ConfigureAwait(false);
            }
            catch (Exception exception) when (IsPredictionFailure(exception))
            {
                _logger.LogWarning(
                    exception,
                    "Prédiction SLA indisponible pour le ticket {TicketId}.",
                    ticket.Id);
            }

            SatisfactionPredictionResponse? satisfactionPrediction = null;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                satisfactionPrediction = cancellationToken.CanBeCanceled
                    ? await _satisfactionService
                        .PredictAtAsync(ticket, asOfUtc, cancellationToken)
                        .ConfigureAwait(false)
                    : await _satisfactionService
                        .PredictAtAsync(ticket, asOfUtc)
                        .ConfigureAwait(false);
            }
            catch (Exception exception) when (IsPredictionFailure(exception))
            {
                _logger.LogWarning(
                    exception,
                    "Prédiction satisfaction indisponible pour le ticket {TicketId}.",
                    ticket.Id);
            }

            var slaAlreadyOverdue = string.Equals(
                slaPrediction?.StatutPrediction,
                SlaPredictionStatuses.AlreadyOverdue,
                StringComparison.Ordinal);
            var slaIsOutOfDomain = string.Equals(
                slaPrediction?.StatutPrediction,
                SlaPredictionStatuses.OutOfDomain,
                StringComparison.Ordinal);
            var hasFutureSlaRiskPrediction =
                slaPrediction is not null
                && string.Equals(
                    slaPrediction.StatutPrediction,
                    SlaPredictionStatuses.FutureBreachRisk,
                    StringComparison.Ordinal)
                && slaPrediction.ProbabiliteDepassement is float probability
                && float.IsFinite(probability)
                && probability is >= 0f and <= 1f
                && slaPrediction.NiveauRisque.HasValue;
            var slaAvailable = slaAlreadyOverdue || hasFutureSlaRiskPrediction;
            var satisfactionAvailable = satisfactionPrediction is not null;
            if (hasFutureSlaRiskPrediction)
                slaSucceeded++;
            else if (slaIsOutOfDomain)
                slaOutOfDomain++;
            else if (slaPrediction is not null && !slaAlreadyOverdue && !slaIsOutOfDomain)
            {
                _logger.LogWarning(
                    "Résultat SlaRisk invalide pour le ticket {TicketId}: statut={PredictionStatus}, probabilité={Probability}.",
                    ticket.Id,
                    slaPrediction.StatutPrediction,
                    slaPrediction.ProbabiliteDepassement);
            }

            if (satisfactionAvailable)
                satisfactionSucceeded++;

            snapshots.Add(new PredictiveTicketSnapshot
            {
                TicketId = ticket.Id,
                Title = ticket.Titre,
                ClientId = ticket.ClientId,
                ClientName = ticket.Client?.RaisonSociale ?? "Non spécifié",
                AgentId = ticket.AgentPrincipalId,
                AgentName = ticket.AgentPrincipal is null
                    ? "Non assigné"
                    : $"{ticket.AgentPrincipal.Prenom} {ticket.AgentPrincipal.Nom}".Trim(),
                CategoryId = ticket.CategorieId,
                CategoryName = Enum.IsDefined(typeof(TicketCategory), ticket.CategorieId)
                    ? ((TicketCategory)ticket.CategorieId).ToString()
                    : $"Catégorie inconnue ({ticket.CategorieId})",
                Priority = ticket.Priorite,
                CreatedAt = ticket.DateCreation,
                SlaPredictionAvailable = slaAvailable,
                SlaAlreadyOverdue = slaAlreadyOverdue,
                SlaOutOfDomain = slaIsOutOfDomain,
                SlaRiskScore = hasFutureSlaRiskPrediction
                    ? slaPrediction!.ProbabiliteDepassement
                    : null,
                SlaRiskLevel = hasFutureSlaRiskPrediction
                    ? slaPrediction!.NiveauRisque
                    : null,
                SlaRemainingHours = slaPrediction?.HeuresRestantes,
                SatisfactionPredictionAvailable = satisfactionAvailable,
                PredictedSatisfaction = satisfactionPrediction?.NotePredite,
                PredictedSatisfactionLevel = satisfactionPrediction?.Niveau,
                PredictionAsOfUtc = asOfUtc,
                SlaModelGenerationId = slaPrediction?.ModelGenerationId,
                SlaModelVersion = slaPrediction?.ModelVersion,
                SlaModelArtifactHash = slaPrediction?.ModelArtifactHash,
                SlaModelMetadataHash = slaPrediction?.ModelMetadataHash,
                SatisfactionModelGenerationId = satisfactionPrediction?.ModelGenerationId,
                SatisfactionModelVersion = satisfactionPrediction?.ModelVersion,
                SatisfactionModelArtifactHash = satisfactionPrediction?.ModelArtifactHash,
                SatisfactionModelMetadataHash = satisfactionPrediction?.ModelMetadataHash,
                TopsisEligible = slaAvailable && satisfactionAvailable,
                PredictionCompleteness = slaAvailable && satisfactionAvailable
                    ? PredictionCompleteness.Complete
                    : slaAvailable || satisfactionAvailable
                        ? PredictionCompleteness.Partial
                        : PredictionCompleteness.Unavailable
            });
        }

        return new PredictiveDashboardPredictionPass(
            asOfUtc,
            tickets,
            snapshots,
            slaSucceeded,
            satisfactionSucceeded,
            slaOutOfDomain);
    }

    private sealed record DashboardCacheContext(IReadOnlyList<Ticket> OpenTickets);

    private sealed record DashboardModelFingerprint(
        string Name,
        int? Version,
        string? ArtifactSha256,
        string? MetadataSha256,
        int? FeatureSchemaVersion,
        string? ModelInputContractHash);

    private static bool IsPredictionFailure(Exception exception) =>
        exception is MlPredictionException
            or MlModelNotFoundException
            or PredictionNotApplicableException
            or MlFeatureSchemaMismatchException;
}

/// <summary>
/// Request-scoped result of the single SLA and satisfaction prediction pass.
/// </summary>
public sealed class PredictiveDashboardPredictionPass
{
    public PredictiveDashboardPredictionPass(
        DateTime asOfUtc,
        IReadOnlyList<Ticket> tickets,
        IReadOnlyList<PredictiveTicketSnapshot> snapshots,
        int slaPredictionsSucceeded,
        int satisfactionPredictionsSucceeded,
        int slaPredictionsOutOfDomain = 0)
    {
        AsOfUtc = asOfUtc;
        Tickets = tickets ?? throw new ArgumentNullException(nameof(tickets));
        Snapshots = snapshots ?? throw new ArgumentNullException(nameof(snapshots));
        SlaPredictionsSucceeded = slaPredictionsSucceeded;
        SatisfactionPredictionsSucceeded = satisfactionPredictionsSucceeded;
        SlaPredictionsOutOfDomain = slaPredictionsOutOfDomain;
    }

    public DateTime AsOfUtc { get; }
    public IReadOnlyList<Ticket> Tickets { get; }
    public IReadOnlyList<PredictiveTicketSnapshot> Snapshots { get; }
    public int PopulationTotal => Snapshots.Count;
    public int SlaPredictionsSucceeded { get; }
    public int SlaPredictionsOutOfDomain { get; }
    public int SatisfactionPredictionsSucceeded { get; }
    public int SlaPredictionsFailed =>
        PopulationTotal
        - SlaPredictionsSucceeded
        - SlaPredictionsOutOfDomain
        - Snapshots.Count(snapshot => snapshot.SlaPredictionAvailable && snapshot.SlaAlreadyOverdue);
    public int SatisfactionPredictionsFailed => PopulationTotal - SatisfactionPredictionsSucceeded;
    public int FullyAnalyzedCount => Snapshots.Count(snapshot => snapshot.TopsisEligible);
    public int IncompletePredictionCount => PopulationTotal - FullyAnalyzedCount;
}
