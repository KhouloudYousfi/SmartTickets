using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.ML.DTOs;
using SmartTickets.ML.Exceptions;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Ranking.DTOs;
using SmartTickets.ML.Ranking.Engine;
using SmartTickets.ML.Ranking.Models;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using SmartTickets.ML.Utilities;

namespace SmartTickets.ML.Ranking.Services;

/// <summary>
/// Service d'orchestration du classement TOPSIS.
///
/// Responsabilités :
/// <list type="bullet">
///   <item>Récupérer les tickets ouverts et leurs caractéristiques métier.</item>
///   <item>Appeler les modèles ML de risque SLA et de satisfaction pour obtenir les prédictions.</item>
///   <item>Construire les <see cref="TopsisCriteriaVector"/> à partir des données brutes et des prédictions.</item>
///   <item>Déléguer le calcul mathématique au <see cref="IRankingEngine"/>.</item>
///   <item>Générer une explication lisible pour chaque ticket classé.</item>
///   <item>Préparer la réponse API (<see cref="RankingResponse"/>).</item>
/// </list>
///
/// Ce service ne contient AUCUN algorithme de classement. Il est purement
/// un orchestrateur entre le domaine métier (tickets, prédictions ML) et
/// le moteur algorithmique TOPSIS.
/// </summary>
public sealed class TopsisRankingService : ITopsisRankingService
{
    private readonly ISlaPredictionService _slaService;
    private readonly ISatisfactionPredictionService _satisfactionService;
    private readonly IRankingEngine _rankingEngine;
    private readonly IOptions<TopsisWeights> _weights;
    private readonly ILogger<TopsisRankingService> _logger;

    /// <summary>
    /// Initialise une nouvelle instance du service d'orchestration TOPSIS.
    /// </summary>
    public TopsisRankingService(
        ISlaPredictionService slaService,
        ISatisfactionPredictionService satisfactionService,
        IRankingEngine rankingEngine,
        IOptions<TopsisWeights> weights,
        ILogger<TopsisRankingService> logger)
    {
        _slaService = slaService ?? throw new ArgumentNullException(nameof(slaService));
        _satisfactionService = satisfactionService ?? throw new ArgumentNullException(nameof(satisfactionService));
        _rankingEngine = rankingEngine ?? throw new ArgumentNullException(nameof(rankingEngine));
        _weights = weights ?? throw new ArgumentNullException(nameof(weights));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RankingResponse>> RankAsync(
        IReadOnlyCollection<Ticket> tickets)
    {
        return await RankAsync(tickets, topN: tickets.Count).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RankingResponse>> RankAsync(
        IReadOnlyCollection<Ticket> tickets,
        int topN)
    {
        return await RankAsync(tickets, topN, DateTime.UtcNow).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<RankingResponse>> RankAsync(
        IReadOnlyCollection<Ticket> tickets,
        int topN,
        DateTime asOf)
    {
        return RankAsync(tickets, topN, asOf, CancellationToken.None);
    }

    public async Task<IReadOnlyList<RankingResponse>> RankAsync(
        IReadOnlyCollection<Ticket> tickets,
        int topN,
        DateTime asOf,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tickets);

        if (topN < 0)
            throw new ArgumentOutOfRangeException(nameof(topN), "topN doit être positif ou égal à zéro pour retourner tout le classement.");

        var requestedTopN = topN == 0 ? tickets.Count : topN;

        if (tickets.Select(ticket => ticket.Id).Distinct().Count() != tickets.Count)
            throw new ArgumentException("Les tickets fournis au classement doivent avoir des identifiants uniques.", nameof(tickets));

        if (tickets.Count == 0)
        {
            _logger.LogDebug("Aucun ticket fourni — classement vide.");
            return Array.Empty<RankingResponse>();
        }

        if (!_weights.Value.IsValid)
        {
            throw new InvalidOperationException(
                "Les poids TOPSIS doivent être finis, compris entre 0 et 1 et leur somme doit être égale à 1.0. " +
                "Vérifiez la configuration 'TopsisWeights' dans appsettings.json.");
        }

        _logger.LogInformation(
            "Démarrage du classement TOPSIS pour {Count} tickets.",
            tickets.Count);

        var predictions = await CollectPredictionsAsync(tickets, asOf, cancellationToken).ConfigureAwait(false);
        var vectors = BuildCriteriaVectors(tickets, predictions, asOf);
        var results = _rankingEngine.Rank(vectors, _weights.Value);
        var responses = BuildResponses(tickets, vectors, results, predictions, asOf);

        if (requestedTopN < responses.Count)
        {
            responses = responses.Take(requestedTopN).ToList();
        }

        _logger.LogInformation(
            "Classement TOPSIS terminé. {Count} tickets classés. Top : Ticket {TopId} (coefficient {TopCoeff:F4}).",
            responses.Count,
            responses.Count > 0 ? responses[0].TicketId : 0,
            responses.Count > 0 ? responses[0].ClosenessCoefficient : 0);

        return responses;
    }

    public async Task<IReadOnlyList<RankingResponse>> RankAsync(
        IReadOnlyCollection<Ticket> tickets,
        IReadOnlyCollection<PredictiveTicketSnapshot> snapshots,
        int topN,
        DateTime asOf)
    {
        ArgumentNullException.ThrowIfNull(tickets);
        ArgumentNullException.ThrowIfNull(snapshots);

        if (topN < 0)
            throw new ArgumentOutOfRangeException(nameof(topN));

        if (!CanUseSnapshotsForPopulation(tickets, snapshots, asOf))
            return await RankAsync(tickets, topN, asOf, CancellationToken.None).ConfigureAwait(false);

        if (tickets.Count == 0)
            return Array.Empty<RankingResponse>();

        if (!_weights.Value.IsValid)
            throw new InvalidOperationException("Les poids TOPSIS sont invalides.");

        var snapshotById = snapshots.ToDictionary(snapshot => snapshot.TicketId);
        var orderedSnapshots = tickets
            .Select(ticket => snapshotById[ticket.Id])
            .ToList();
        var predictions = new PredictionBundle
        {
            Tickets = tickets.ToList(),
            Sla = orderedSnapshots
                .Select(snapshot => new SlaPredictionResponse
                {
                    StatutPrediction = snapshot.SlaAlreadyOverdue
                        ? SlaPredictionStatuses.AlreadyOverdue
                        : SlaPredictionStatuses.FutureBreachRisk,
                    ProbabiliteDepassement = snapshot.SlaRiskScore,
                    NiveauRisque = snapshot.SlaRiskLevel ?? NiveauRisque.Faible,
                    HeuresRestantes = snapshot.SlaRemainingHours ?? 0f
                })
                .Cast<SlaPredictionResponse?>()
                .ToList(),
            Satisfaction = orderedSnapshots
                .Select(snapshot => new SatisfactionPredictionResponse
                {
                    NotePredite = snapshot.PredictedSatisfaction!.Value,
                    Niveau = SatisfactionLevelClassifier.Classify(snapshot.PredictedSatisfaction.Value)
                })
                .Cast<SatisfactionPredictionResponse?>()
                .ToList(),
            SlaRemainingHours = orderedSnapshots
                .Select(snapshot => snapshot.SlaRemainingHours)
                .ToList(),
            SlaAvailable = orderedSnapshots.Select(_ => true).ToList(),
            SatisfactionAvailable = orderedSnapshots.Select(_ => true).ToList()
        };

        var vectors = BuildCriteriaVectors(tickets, predictions, asOf);
        var results = _rankingEngine.Rank(vectors, _weights.Value);
        var responses = BuildResponses(tickets, vectors, results, predictions, asOf);
        var requestedTopN = topN == 0 ? responses.Count : topN;

        return responses.Take(requestedTopN).ToList();
    }

    public async Task<RankingSummaryResponse> RankWithSummaryAsync(
        IReadOnlyCollection<Ticket> tickets,
        IReadOnlyCollection<PredictiveTicketSnapshot> snapshots,
        int topN,
        DateTime asOf,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tickets);
        ArgumentNullException.ThrowIfNull(snapshots);
        cancellationToken.ThrowIfCancellationRequested();

        if (topN < 0)
            throw new ArgumentOutOfRangeException(nameof(topN));

        if (!CanUseSnapshotsForPopulation(tickets, snapshots, asOf))
        {
            return await RankWithSummaryAsync(tickets, topN, asOf, cancellationToken)
                .ConfigureAwait(false);
        }

        var allRankings = await RankAsync(tickets, snapshots, topN: 0, asOf).ConfigureAwait(false);
        var rankedList = allRankings.ToList();
        var snapshotById = snapshots.ToDictionary(snapshot => snapshot.TicketId);
        var exclusionReasons = new RankingExclusionReasons();
        var unrankedTickets = BuildDurationUnavailableTickets(tickets);
        exclusionReasons.EstimatedDurationUnavailable = unrankedTickets.Count;

        foreach (var ticket in tickets)
        {
            if (!snapshotById.TryGetValue(ticket.Id, out var snapshot))
            {
                exclusionReasons.SlaUnavailable++;
                exclusionReasons.SatisfactionUnavailable++;
                continue;
            }

            if (!snapshot.TopsisEligible)
            {
                if (!snapshot.SlaPredictionAvailable && !snapshot.SlaAlreadyOverdue)
                    exclusionReasons.SlaUnavailable++;
                else if (snapshot.SlaRiskScore is float slaProbability &&
                         (!float.IsFinite(slaProbability) || slaProbability is < 0f or > 1f))
                    exclusionReasons.InvalidSlaProbability++;

                if (!snapshot.SatisfactionPredictionAvailable)
                    exclusionReasons.SatisfactionUnavailable++;
                else if (snapshot.PredictedSatisfaction is float satisfaction &&
                         (!float.IsFinite(satisfaction) || satisfaction is < 1f or > 5f))
                    exclusionReasons.InvalidSatisfactionScore++;
            }
        }

        return new RankingSummaryResponse
        {
            Rankings = topN == 0 ? rankedList : rankedList.Take(topN).ToList(),
            UnrankedTickets = unrankedTickets,
            TotalPopulation = tickets.Count,
            EligibleForRanking = rankedList.Count,
            ExcludedCount = tickets.Count - rankedList.Count,
            ExclusionReasons = exclusionReasons
        };
    }

    public Task<RankingSummaryResponse> RankWithSummaryAsync(
        IReadOnlyCollection<Ticket> tickets,
        int topN,
        DateTime asOf)
    {
        return RankWithSummaryAsync(tickets, topN, asOf, CancellationToken.None);
    }

    public async Task<RankingSummaryResponse> RankWithSummaryAsync(
        IReadOnlyCollection<Ticket> tickets,
        int topN,
        DateTime asOf,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tickets);

        if (topN < 0)
            throw new ArgumentOutOfRangeException(nameof(topN), "topN doit être positif ou égal à zéro pour retourner tout le classement.");

        if (tickets.Select(ticket => ticket.Id).Distinct().Count() != tickets.Count)
            throw new ArgumentException("Les tickets fournis au classement doivent avoir des identifiants uniques.", nameof(tickets));

        var ticketList = tickets.ToList();
        if (ticketList.Count == 0)
        {
            return new RankingSummaryResponse
            {
                Rankings = Array.Empty<RankingResponse>(),
                TotalPopulation = 0,
                EligibleForRanking = 0,
                ExcludedCount = 0,
                ExclusionReasons = new RankingExclusionReasons()
            };
        }

        if (!_weights.Value.IsValid)
            throw new InvalidOperationException("Les poids TOPSIS doivent être finis, compris entre 0 et 1 et leur somme doit être égale à 1.0.");

        var predictions = await CollectPredictionsAsync(ticketList, asOf, cancellationToken).ConfigureAwait(false);
        var exclusionReasons = new RankingExclusionReasons();
        var unrankedTickets = BuildDurationUnavailableTickets(ticketList);
        exclusionReasons.EstimatedDurationUnavailable = unrankedTickets.Count;
        var candidateVectors = new List<TopsisCriteriaVector>(ticketList.Count);

        for (var i = 0; i < ticketList.Count; i++)
        {
            var ticket = ticketList[i];
            var sla = predictions.Sla[i];
            var satisfaction = predictions.Satisfaction[i];

            if (!HasValidEstimatedDuration(ticket))
                continue;

            if (predictions.InvalidSlaProbability[i])
            {
                exclusionReasons.InvalidSlaProbability++;
                continue;
            }

            if (sla is null || !predictions.SlaAvailable[i])
            {
                exclusionReasons.SlaUnavailable++;
                continue;
            }

            if (predictions.InvalidSatisfactionScore[i])
            {
                exclusionReasons.InvalidSatisfactionScore++;
                continue;
            }

            if (satisfaction is null || !predictions.SatisfactionAvailable[i])
            {
                exclusionReasons.SatisfactionUnavailable++;
                continue;
            }

            if (!IsUsableSlaAssessment(sla))
            {
                if (sla.ProbabiliteDepassement.HasValue
                    && !IsValidSlaProbability(sla.ProbabiliteDepassement.Value))
                    exclusionReasons.InvalidSlaProbability++;
                else
                    exclusionReasons.SlaUnavailable++;
                continue;
            }

            if (!IsValidSatisfactionScore(satisfaction.NotePredite))
            {
                exclusionReasons.InvalidSatisfactionScore++;
                continue;
            }

            candidateVectors.Add(new TopsisCriteriaVector
            {
                TicketId = ticket.Id,
                Priorite = MapPrioriteToScore(ticket.Priorite),
                Anciennete = FeatureCalculator.GetAncienneteHeures(ticket.DateCreation, asOf),
                RisqueSla = IsAlreadyOverdue(sla) ? 1d : sla.ProbabiliteDepassement!.Value,
                SlaAlreadyOverdue = IsAlreadyOverdue(sla),
                Satisfaction = satisfaction.NotePredite,
                DureeEstimee = ticket.Intervention!.DureeEstimeeMinutes,
                NombreCollaborateurs = ticket.Collaborateurs?.Select(collaborateur => collaborateur.AgentId).Distinct().Count() ?? 0
            });
        }

        var eligibleForRanking = candidateVectors.Count;
        if (eligibleForRanking == 0)
        {
            return new RankingSummaryResponse
            {
                Rankings = Array.Empty<RankingResponse>(),
                TotalPopulation = ticketList.Count,
                EligibleForRanking = 0,
                ExcludedCount = ticketList.Count,
                ExclusionReasons = exclusionReasons,
                UnrankedTickets = unrankedTickets
            };
        }

        var results = _rankingEngine.Rank(candidateVectors, _weights.Value);
        var responses = BuildResponses(ticketList, candidateVectors, results, predictions, asOf);
        var requestedTopN = topN == 0 ? responses.Count : topN;
        var rankedResponses = responses.Take(requestedTopN).ToList();

        return new RankingSummaryResponse
        {
            Rankings = rankedResponses,
            UnrankedTickets = unrankedTickets,
            TotalPopulation = ticketList.Count,
            EligibleForRanking = eligibleForRanking,
            ExcludedCount = ticketList.Count - eligibleForRanking,
            ExclusionReasons = exclusionReasons
        };
    }

    public Task<RankingDiagnosticSnapshot> RankDiagnosticAsync(
        IReadOnlyCollection<Ticket> tickets,
        DateTime asOf)
    {
        return RankDiagnosticAsync(tickets, asOf, CancellationToken.None);
    }

    public async Task<RankingDiagnosticSnapshot> RankDiagnosticAsync(
        IReadOnlyCollection<Ticket> tickets,
        DateTime asOf,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tickets);
        if (tickets.Count == 0)
            return new RankingDiagnosticSnapshot { AsOf = asOf };

        var predictionStopwatch = Stopwatch.StartNew();
        var predictions = await CollectPredictionsAsync(tickets, asOf, cancellationToken).ConfigureAwait(false);
        predictionStopwatch.Stop();
        var criteriaStopwatch = Stopwatch.StartNew();
        var vectors = BuildCriteriaVectors(tickets, predictions, asOf);
        criteriaStopwatch.Stop();
        var topsisStopwatch = Stopwatch.StartNew();
        var results = _rankingEngine.Rank(vectors, _weights.Value);
        topsisStopwatch.Stop();
        var resultById = results.ToDictionary(r => r.TicketId);
        var ticketList = tickets.ToList();
        var ticketIds = string.Join(",", ticketList.Select(t => t.Id).OrderBy(id => id));
        var ticketIdsHash = ComputeHash(ticketIds);
        var configurationHash = ComputeHash(string.Join(",", _weights.Value.ToArray()));
        var slaGenerations = GetModelGenerations(
            predictions.Sla,
            "SlaRisk",
            prediction => prediction.ModelGenerationId,
            prediction => prediction.ModelVersion,
            prediction => prediction.ModelArtifactHash,
            prediction => prediction.ModelMetadataHash);
        var satisfactionGenerations = GetModelGenerations(
            predictions.Satisfaction,
            "Satisfaction",
            prediction => prediction.ModelGenerationId,
            prediction => prediction.ModelVersion,
            prediction => prediction.ModelArtifactHash,
            prediction => prediction.ModelMetadataHash);
        var mappingStopwatch = Stopwatch.StartNew();
        var predictionIndexByTicketId = predictions.Tickets
            .Select((ticket, index) => (ticket.Id, index))
            .ToDictionary(item => item.Id, item => item.index);
        var diagnosticEntries = vectors.Select(vector =>
        {
            var result = resultById[vector.TicketId];
            var predictionIndex = predictionIndexByTicketId[vector.TicketId];
            return new RankingDiagnosticEntry
            {
                TicketId = vector.TicketId,
                RawValues = vector.ToArray(),
                NormalizedValues = result.NormalizedValues,
                WeightedValues = result.WeightedValues,
                IdealPositive = result.IdealPositive,
                IdealNegative = result.IdealNegative,
                DistancePositive = result.DistancePositive,
                DistanceNegative = result.DistanceNegative,
                ClosenessCoefficient = result.ClosenessCoefficient,
                Rank = result.Rank,
                SlaPredictionAvailable = predictions.SlaAvailable[predictionIndex],
                SatisfactionPredictionAvailable = predictions.SatisfactionAvailable[predictionIndex]
            };
        }).OrderBy(e => e.Rank).ToList();
        mappingStopwatch.Stop();

        return new RankingDiagnosticSnapshot
        {
            AsOf = asOf,
            PopulationCount = ticketList.Count,
            PopulationHash = ComputeHash($"Open|{ticketIds}"),
            TicketIdsHash = ticketIdsHash,
            ConfigurationHash = configurationHash,
            PredictionMilliseconds = predictionStopwatch.Elapsed.TotalMilliseconds,
            SlaPredictionMilliseconds = predictions.SlaMilliseconds,
            SatisfactionPredictionMilliseconds = predictions.SatisfactionMilliseconds,
            CriteriaMilliseconds = criteriaStopwatch.Elapsed.TotalMilliseconds,
            TopsisMilliseconds = topsisStopwatch.Elapsed.TotalMilliseconds,
            MappingMilliseconds = mappingStopwatch.Elapsed.TotalMilliseconds,
            Weights = _weights.Value.ToArray(),
            CriterionDirections = TopsisWeights.GetCriterionTypes()
                .Select(direction => direction.ToString())
                .ToArray(),
            ModelGenerationsSla = slaGenerations,
            ModelGenerationsSatisfaction = satisfactionGenerations,
            ModelVersionSla = slaGenerations.Count == 1 ? slaGenerations[0].Version : null,
            ModelVersionSatisfaction = satisfactionGenerations.Count == 1 ? satisfactionGenerations[0].Version : null,
            ModelHashSla = slaGenerations.Count == 1 ? slaGenerations[0].Hash : null,
            ModelHashSatisfaction = satisfactionGenerations.Count == 1 ? satisfactionGenerations[0].Hash : null,
            Entries = diagnosticEntries
        };
    }

    private static IReadOnlyList<RankingDiagnosticModel> GetModelGenerations<TResponse>(
        IEnumerable<TResponse?> predictions,
        string modelName,
        Func<TResponse, string?> generationId,
        Func<TResponse, int?> version,
        Func<TResponse, string?> artifactHash,
        Func<TResponse, string?> metadataHash)
        where TResponse : class
        => predictions
            .Where(prediction =>
                prediction is not null
                && generationId(prediction) is not null
                && version(prediction).HasValue
                && !string.IsNullOrWhiteSpace(artifactHash(prediction))
                && !string.IsNullOrWhiteSpace(metadataHash(prediction)))
            .GroupBy(prediction => generationId(prediction!), StringComparer.Ordinal)
            .Select(group =>
            {
                var prediction = group.First()!;
                return new RankingDiagnosticModel
                {
                    Name = modelName,
                    Version = version(prediction)!.Value,
                    Hash = artifactHash(prediction)!,
                    MetadataHash = metadataHash(prediction)!
                };
            })
            .OrderBy(generation => generation.Version)
            .ThenBy(generation => generation.Hash, StringComparer.Ordinal)
            .ToArray();

    private static string ComputeHash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static bool CanUseSnapshotsForPopulation(
        IReadOnlyCollection<Ticket> tickets,
        IReadOnlyCollection<PredictiveTicketSnapshot> snapshots,
        DateTime asOf)
    {
        if (tickets.Count != snapshots.Count)
            return false;

        if (tickets.Count == 0)
            return true;

        if (tickets.Select(ticket => ticket.Id).Distinct().Count() != tickets.Count
            || snapshots.Select(snapshot => snapshot.TicketId).Distinct().Count() != snapshots.Count)
        {
            return false;
        }

        var snapshotById = snapshots.ToDictionary(snapshot => snapshot.TicketId);
        ModelPredictionIdentity? slaIdentity = null;
        ModelPredictionIdentity? satisfactionIdentity = null;

        foreach (var ticket in tickets)
        {
            if (!snapshotById.TryGetValue(ticket.Id, out var snapshot)
                || snapshot.PredictionAsOfUtc != asOf
                || !snapshot.TopsisEligible
                || !snapshot.SlaPredictionAvailable
                || !snapshot.SatisfactionPredictionAvailable
                || snapshot.PredictedSatisfaction is not float satisfaction
                || !IsValidSatisfactionScore(satisfaction))
            {
                return false;
            }

            if (snapshot.SlaAlreadyOverdue)
            {
                if (snapshot.SlaRiskScore.HasValue)
                    return false;
            }
            else
            {
                if (snapshot.SlaRiskScore is not float probability
                    || !IsValidSlaProbability(probability)
                    || !TryGetModelIdentity(
                        snapshot.SlaModelGenerationId,
                        snapshot.SlaModelVersion,
                        snapshot.SlaModelArtifactHash,
                        snapshot.SlaModelMetadataHash,
                        out var currentSlaIdentity))
                {
                    return false;
                }

                if (slaIdentity.HasValue && slaIdentity.Value != currentSlaIdentity)
                    return false;

                slaIdentity = currentSlaIdentity;
            }

            if (!TryGetModelIdentity(
                    snapshot.SatisfactionModelGenerationId,
                    snapshot.SatisfactionModelVersion,
                    snapshot.SatisfactionModelArtifactHash,
                    snapshot.SatisfactionModelMetadataHash,
                    out var currentSatisfactionIdentity))
            {
                return false;
            }

            if (satisfactionIdentity.HasValue && satisfactionIdentity.Value != currentSatisfactionIdentity)
                return false;

            satisfactionIdentity = currentSatisfactionIdentity;
        }

        return true;
    }

    private static bool TryGetModelIdentity(
        string? generationId,
        int? version,
        string? artifactHash,
        string? metadataHash,
        out ModelPredictionIdentity identity)
    {
        if (string.IsNullOrWhiteSpace(generationId)
            || !version.HasValue
            || string.IsNullOrWhiteSpace(artifactHash)
            || string.IsNullOrWhiteSpace(metadataHash))
        {
            identity = default;
            return false;
        }

        identity = new ModelPredictionIdentity(
            generationId,
            version.Value,
            artifactHash,
            metadataHash);
        return true;
    }

    private static void EnsureConsistentModelGeneration(
        string modelName,
        IEnumerable<(string? GenerationId, int? Version, string? ArtifactHash, string? MetadataHash)> predictions)
    {
        var identities = predictions.ToArray();
        if (identities.Length == 0
            || identities.All(identity =>
                identity.GenerationId is null
                && identity.Version is null
                && identity.ArtifactHash is null
                && identity.MetadataHash is null))
        {
            return;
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
                "La génération du modèle a changé pendant le calcul; le classement doit être recalculé.");
        }
    }

    private readonly record struct ModelPredictionIdentity(
        string GenerationId,
        int Version,
        string ArtifactHash,
        string MetadataHash);

    /// <summary>
    /// Collecte les prédictions ML pour chaque ticket.
    /// TOPSIS utilise les prédictions nécessaires et échoue explicitement si
    /// une prédiction requise est indisponible.
    /// </summary>
    private async Task<PredictionBundle> CollectPredictionsAsync(
        IReadOnlyCollection<Ticket> tickets,
        DateTime asOf,
        CancellationToken cancellationToken = default)
    {
        var ticketList = tickets.ToList();

        var slaPredictions = new List<SlaPredictionResponse?>(ticketList.Count);
        var satisfactionPredictions = new List<SatisfactionPredictionResponse?>(ticketList.Count);
        var slaMilliseconds = 0d;
        var satisfactionMilliseconds = 0d;
        var slaAvailable = new List<bool>(ticketList.Count);
        var satisfactionAvailable = new List<bool>(ticketList.Count);
        var invalidSlaProbabilities = new List<bool>(ticketList.Count);
        var invalidSatisfactionScores = new List<bool>(ticketList.Count);
        foreach (var ticket in ticketList)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SlaPredictionResponse? sla = null;
            var hasSlaPrediction = true;
            var hasInvalidSlaProbability = false;
            try
            {
                var stopwatch = Stopwatch.StartNew();
                sla = cancellationToken.CanBeCanceled
                    ? await _slaService.PredictAtAsync(ticket, asOf, cancellationToken).ConfigureAwait(false)
                    : await _slaService.PredictAtAsync(ticket, asOf).ConfigureAwait(false);
                stopwatch.Stop();
                slaMilliseconds += stopwatch.Elapsed.TotalMilliseconds;
                if (sla is null)
                {
                    hasSlaPrediction = false;
                }
            }
            catch (Exception ex) when (ex is MlPredictionException
                or MlModelNotFoundException
                or PredictionNotApplicableException
                or MlFeatureSchemaMismatchException)
            {
                _logger.LogWarning(ex,
                    "Prédiction SLA indisponible pour le ticket {TicketId}; exclusion du ticket du calcul TOPSIS.",
                    ticket.Id);
                hasSlaPrediction = false;
            }

            if (sla is not null && !IsUsableSlaAssessment(sla))
            {
                _logger.LogWarning(
                    "Prédiction SLA invalide pour le ticket {TicketId}; probabilité={Probability}. Ticket exclu du ranking.",
                    ticket.Id,
                    sla.ProbabiliteDepassement);
                hasSlaPrediction = false;
                hasInvalidSlaProbability = sla.ProbabiliteDepassement.HasValue
                    && !IsValidSlaProbability(sla.ProbabiliteDepassement.Value);
                sla = null;
            }

            slaPredictions.Add(sla);
            slaAvailable.Add(hasSlaPrediction && sla is not null);
            invalidSlaProbabilities.Add(hasInvalidSlaProbability);

            // Satisfaction prediction
            SatisfactionPredictionResponse? satisfaction = null;
            var hasSatisfactionPrediction = true;
            var hasInvalidSatisfactionScore = false;
            try
            {
                var stopwatch = Stopwatch.StartNew();
                satisfaction = cancellationToken.CanBeCanceled
                    ? await _satisfactionService
                        .PredictAtAsync(ticket, asOf, cancellationToken)
                        .ConfigureAwait(false)
                    : await _satisfactionService
                        .PredictAtAsync(ticket, asOf)
                        .ConfigureAwait(false);
                stopwatch.Stop();
                satisfactionMilliseconds += stopwatch.Elapsed.TotalMilliseconds;
                if (satisfaction is null)
                {
                    hasSatisfactionPrediction = false;
                }
            }
            catch (Exception ex) when (ex is MlPredictionException
                or MlModelNotFoundException
                or PredictionNotApplicableException
                or MlFeatureSchemaMismatchException)
            {
                _logger.LogWarning(ex,
                    "Prédiction Satisfaction indisponible pour le ticket {TicketId}; exclusion du ticket du calcul TOPSIS.",
                    ticket.Id);
                hasSatisfactionPrediction = false;
            }

            if (satisfaction is not null && !IsValidSatisfactionScore(satisfaction.NotePredite))
            {
                _logger.LogWarning(
                    "Prédiction Satisfaction invalide pour le ticket {TicketId}; note={Score}. Ticket exclu du ranking.",
                    ticket.Id,
                    satisfaction.NotePredite);
                hasSatisfactionPrediction = false;
                hasInvalidSatisfactionScore = true;
                satisfaction = null;
            }

            satisfactionPredictions.Add(satisfaction);
            satisfactionAvailable.Add(hasSatisfactionPrediction && satisfaction is not null);
            invalidSatisfactionScores.Add(hasInvalidSatisfactionScore);
        }

        EnsureConsistentModelGeneration(
            "SlaRisk",
            slaPredictions
                .Where(prediction => prediction is not null && IsFutureSlaProbability(prediction))
                .Select(prediction => (
                    prediction!.ModelGenerationId,
                    prediction.ModelVersion,
                    prediction.ModelArtifactHash,
                    prediction.ModelMetadataHash)));
        EnsureConsistentModelGeneration(
            "Satisfaction",
            satisfactionPredictions
                .Where(prediction => prediction is not null)
                .Select(prediction => (
                    prediction!.ModelGenerationId,
                    prediction.ModelVersion,
                    prediction.ModelArtifactHash,
                    prediction.ModelMetadataHash)));

        return new PredictionBundle
        {
            Tickets = ticketList,
            Sla = slaPredictions,
            Satisfaction = satisfactionPredictions,
            SlaRemainingHours = slaPredictions
                .Select(prediction => prediction is not null && float.IsFinite(prediction.HeuresRestantes) && prediction.HeuresRestantes >= 0
                    ? (float?)prediction.HeuresRestantes
                    : null)
                .ToList(),
            SlaAvailable = slaAvailable,
            SatisfactionAvailable = satisfactionAvailable,
            InvalidSlaProbability = invalidSlaProbabilities,
            InvalidSatisfactionScore = invalidSatisfactionScores,
            SlaMilliseconds = slaMilliseconds,
            SatisfactionMilliseconds = satisfactionMilliseconds
        };
    }

    /// <summary>
    /// Construit les vecteurs de critères TOPSIS à partir des tickets
    /// et de leurs prédictions ML.
    /// </summary>
    private static List<TopsisCriteriaVector> BuildCriteriaVectors(
        IReadOnlyCollection<Ticket> tickets,
        PredictionBundle predictions,
        DateTime asOf)
    {
        var vectors = new List<TopsisCriteriaVector>(tickets.Count);
        var ticketList = tickets.ToList();

        for (int i = 0; i < ticketList.Count; i++)
        {
            var ticket = ticketList[i];
            var sla = predictions.Sla[i];
            var satisfaction = predictions.Satisfaction[i];

            if (sla is null || satisfaction is null)
                continue;

            if (!IsUsableSlaAssessment(sla)
                || !IsValidSatisfactionScore(satisfaction.NotePredite)
                || !predictions.SlaAvailable[i]
                || !predictions.SatisfactionAvailable[i]
                || !HasValidEstimatedDuration(ticket))
            {
                continue;
            }

            // Resolution/Anomaly runtime is absent. Build vector using active criteria only.
            // DureeEstimee is taken from the domain ticket (minutes) when it is available.
            // Other removed criteria (TempsResolution, ScoreAnomalie, NombreMessages) are excluded.
            double dureeEstimee = ticket.Intervention!.DureeEstimeeMinutes;

            vectors.Add(new TopsisCriteriaVector
            {
                TicketId = ticket.Id,
                Priorite = MapPrioriteToScore(ticket.Priorite),
                // Anciennete mesure depuis combien de temps CE ticket ouvert traine
                // au moment du classement — ce n'est pas une feature ML soumise a la
                // politique AS_OF = DateCreation (qui ne s'applique qu'a l'entrainement
                // et l'inference des modeles SlaRisk/Satisfaction). Reference = maintenant,
                // sinon start >= end et la fonction retourne toujours 0 (bug corrige ici).
                Anciennete = FeatureCalculator.GetAncienneteHeures(ticket.DateCreation, asOf),
                RisqueSla = IsAlreadyOverdue(sla) ? 1d : sla.ProbabiliteDepassement!.Value,
                SlaAlreadyOverdue = IsAlreadyOverdue(sla),
                Satisfaction = satisfaction.NotePredite,
                DureeEstimee = dureeEstimee,
                NombreCollaborateurs = ticket.Collaborateurs?.Select(collaborateur => collaborateur.AgentId).Distinct().Count() ?? 0
            });
        }

        return vectors;
    }

    private static bool IsFutureSlaProbability(SlaPredictionResponse response)
    {
        if (!string.Equals(
                response.StatutPrediction,
                SlaPredictionStatuses.FutureBreachRisk,
                StringComparison.Ordinal)
            || !response.ProbabiliteDepassement.HasValue)
        {
            return false;
        }

        return IsValidSlaProbability(response.ProbabiliteDepassement.Value);
    }

    private static bool IsAlreadyOverdue(SlaPredictionResponse response) =>
        string.Equals(
            response.StatutPrediction,
            SlaPredictionStatuses.AlreadyOverdue,
            StringComparison.Ordinal)
        && !response.ProbabiliteDepassement.HasValue;

    private static bool IsUsableSlaAssessment(SlaPredictionResponse response) =>
        IsAlreadyOverdue(response) || IsFutureSlaProbability(response);

    private static bool IsValidSlaProbability(float probability)
    {
        var value = (double)probability;
        return !double.IsNaN(value)
            && !double.IsInfinity(value)
            && value >= 0d
            && value <= 1d;
    }

    private static bool IsValidSatisfactionScore(float score)
    {
        var value = (double)score;
        return !double.IsNaN(value)
            && !double.IsInfinity(value)
            && value >= 1d
            && value <= 5d;
    }

    private static bool HasValidEstimatedDuration(Ticket ticket)
    {
        return ticket.Intervention is not null
            && ticket.Intervention.DureeEstimeeMinutes >= 0;
    }

    private static List<UnrankedTicketResponse> BuildDurationUnavailableTickets(
        IEnumerable<Ticket> tickets) =>
        tickets
            .Where(ticket => !HasValidEstimatedDuration(ticket))
            .Select(ticket => new UnrankedTicketResponse
            {
                TicketId = ticket.Id,
                Reference = string.IsNullOrWhiteSpace(ticket.CodeUnidesk) ? $"#{ticket.Id}" : ticket.CodeUnidesk,
                TitreTicket = ticket.Titre,
                NomClient = ticket.Client?.RaisonSociale ?? "Non spécifié",
                Priorite = ticket.Priorite.ToString(),
                Reason = "Durée estimée indisponible"
            })
            .ToList();

    /// <summary>
    /// Mappe l'énumération <see cref="TicketPriority"/> vers une échelle numérique
    /// utilisable par TOPSIS (0-100).
    /// </summary>
    private static double MapPrioriteToScore(TicketPriority priorite)
    {
        return priorite switch
        {
            TicketPriority.Critical => 100.0,
            TicketPriority.High => 75.0,
            TicketPriority.Medium => 50.0,
            TicketPriority.Low => 25.0,
            _ => 50.0
        };
    }

    /// <summary>
    /// Construit les réponses API à partir des résultats TOPSIS.
    /// </summary>
    private static List<RankingResponse> BuildResponses(
        IReadOnlyCollection<Ticket> tickets,
        List<TopsisCriteriaVector> vectors,
        IReadOnlyList<TopsisResult> results,
        PredictionBundle predictions,
        DateTime asOf)
    {
        var responses = new List<RankingResponse>(results.Count);
        var ticketById = tickets.ToDictionary(t => t.Id);
        var vectorById = vectors.ToDictionary(v => v.TicketId);
        var predictionIndexByTicketId = predictions.Tickets
            .Select((ticket, index) => (ticket.Id, index))
            .ToDictionary(item => item.Id, item => item.index);

        foreach (var result in results)
        {
            if (!ticketById.TryGetValue(result.TicketId, out var ticket))
                continue;

            if (!vectorById.TryGetValue(result.TicketId, out var vector))
                continue;

            var predictionIndex = predictionIndexByTicketId[ticket.Id];
            responses.Add(new RankingResponse
            {
                TicketId = result.TicketId,
                Reference = string.IsNullOrWhiteSpace(ticket.CodeUnidesk) ? $"#{ticket.Id}" : ticket.CodeUnidesk,
                TitreTicket = ticket.Titre,
                NomClient = ticket.Client?.RaisonSociale ?? "Non spécifié",
                AgentPrincipal = ticket.AgentPrincipal is null
                    ? null
                    : $"{ticket.AgentPrincipal.Prenom} {ticket.AgentPrincipal.Nom}".Trim(),
                Statut = ticket.Statut.ToString(),
                DureeEstimeeMinutes = vector.DureeEstimee,
                TempsEcouleMinutes = Math.Max(0d, (asOf - ticket.DateCreation).TotalMinutes),
                TempsAgentPrincipalMinutes = Math.Max(0d, ticket.TempsAgentPrincipalMinutes),
                SlaHeuresRestantes = predictions.SlaRemainingHours[predictionIndex],
                RisqueSla = vector.RisqueSla,
                Satisfaction = vector.Satisfaction,
                SlaPredictionAvailable = predictions.SlaAvailable[predictionIndex],
                SlaAlreadyOverdue = vector.SlaAlreadyOverdue,
                SatisfactionPredictionAvailable = predictions.SatisfactionAvailable[predictionIndex],
                Rank = result.Rank,
                ClosenessCoefficient = result.ClosenessCoefficient,
                Categorie = ((TicketCategory)ticket.CategorieId) switch
                {
                    TicketCategory.HelpDeskSupport => "HelpDesk / Support",
                    TicketCategory.Developpement => "Développement",
                    TicketCategory.Infrastructure => "Infrastructure",
                    _ => "Non spécifiée"
                },
                Secteur = ticket.Client?.Secteur ?? "Non spécifié",
                Priorite = ticket.Priorite.ToString(),
                DateCreation = ticket.DateCreation,
                Timestamp = asOf
            });
        }

        return responses;
    }


    /// <summary>
    /// Regroupement interne des prédictions ML collectées pour un ensemble de tickets.
    /// </summary>
    private sealed class PredictionBundle
    {
        public List<Ticket> Tickets { get; init; } = new();
        public List<SlaPredictionResponse?> Sla { get; init; } = new();
        public List<float?> SlaRemainingHours { get; init; } = new();
        public List<SatisfactionPredictionResponse?> Satisfaction { get; init; } = new();
        public List<bool> SlaAvailable { get; init; } = new();
        public List<bool> SatisfactionAvailable { get; init; } = new();
        public List<bool> InvalidSlaProbability { get; init; } = new();
        public List<bool> InvalidSatisfactionScore { get; init; } = new();
        public double SlaMilliseconds { get; init; }
        public double SatisfactionMilliseconds { get; init; }
    }
}
