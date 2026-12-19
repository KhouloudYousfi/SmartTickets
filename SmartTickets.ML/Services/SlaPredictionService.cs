using System.Linq;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.ML;
using SmartTickets.Core.Entities;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Data.Models;
using SmartTickets.ML.DTOs;
using SmartTickets.ML.Exceptions;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Predictions;
using SmartTickets.ML.Utilities;

namespace SmartTickets.ML.Services;

/// <summary>
/// Service de prediction du risque de depassement SLA.
/// Utilise un modele FastTree Binary Classification avec calibration.
///
/// Exigence : l'entite Ticket passee en parametre doit avoir ses navigation
/// properties chargees (Client, AgentPrincipal, Intervention, Collaborateurs).
/// </summary>
public class SlaPredictionService : ISlaPredictionService
{
    private readonly IModelGenerationRuntime _modelGenerationRuntime;
    private readonly IAgentMetricsProvider _agentMetricsProvider;
    private readonly ICollaboratorMetricsProvider _collaboratorMetricsProvider;
    private readonly IFeatureBuilder<SlaRiskData, SlaRiskFeatureContext> _featureBuilder;
    private readonly IPredictionExplanationService<SlaRiskData> _explanationService;
    private readonly ILogger<SlaPredictionService> _logger;
    private readonly IPredictionUncertaintyCalculator _uncertaintyCalculator;

    /// <summary>
    /// Initialise une nouvelle instance du service.
    /// </summary>
    // Backwards-compatible constructor overload (keeps tests that instantiate without IOptions<MlOptions> working)
    public SlaPredictionService(
        IModelGenerationRuntime modelGenerationRuntime,
        IAgentMetricsProvider agentMetricsProvider,
        ICollaboratorMetricsProvider collaboratorMetricsProvider,
        IFeatureBuilder<SlaRiskData, SlaRiskFeatureContext> featureBuilder,
        IPredictionExplanationService<SlaRiskData> explanationService,
        ILogger<SlaPredictionService> logger,
        IPredictionUncertaintyCalculator uncertaintyCalculator)
        : this(modelGenerationRuntime, agentMetricsProvider, collaboratorMetricsProvider, featureBuilder, explanationService, logger, uncertaintyCalculator, Options.Create(new MlOptions()))
    {
    }

    public SlaPredictionService(
        IModelGenerationRuntime modelGenerationRuntime,
        IAgentMetricsProvider agentMetricsProvider,
        ICollaboratorMetricsProvider collaboratorMetricsProvider,
        IFeatureBuilder<SlaRiskData, SlaRiskFeatureContext> featureBuilder,
        IPredictionExplanationService<SlaRiskData> explanationService,
        ILogger<SlaPredictionService> logger,
        IPredictionUncertaintyCalculator uncertaintyCalculator,
        IOptions<MlOptions> mlOptions)
    {
    _modelGenerationRuntime = modelGenerationRuntime ?? throw new ArgumentNullException(nameof(modelGenerationRuntime));
    _agentMetricsProvider = agentMetricsProvider ?? throw new ArgumentNullException(nameof(agentMetricsProvider));
    _collaboratorMetricsProvider = collaboratorMetricsProvider ?? throw new ArgumentNullException(nameof(collaboratorMetricsProvider));
    _featureBuilder = featureBuilder ?? throw new ArgumentNullException(nameof(featureBuilder));
    _explanationService = explanationService ?? throw new ArgumentNullException(nameof(explanationService));
    _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    _uncertaintyCalculator = uncertaintyCalculator ?? throw new ArgumentNullException(nameof(uncertaintyCalculator));
    }

    /// <inheritdoc />
    public async Task<SlaPredictionResponse> PredictAsync(Ticket ticket)
    {
        return await PredictAtAsync(ticket, DateTime.UtcNow, CancellationToken.None).ConfigureAwait(false);
    }

    public async Task<SlaPredictionResponse> PredictAtAsync(Ticket ticket, DateTime asOfUtc)
    {
        return await PredictAtAsync(ticket, asOfUtc, CancellationToken.None).ConfigureAwait(false);
    }

    public Task<SlaPredictionResponse> PredictAtAsync(
        Ticket ticket,
        DateTime asOfUtc,
        CancellationToken cancellationToken)
        => PredictInternalAsync(ticket, asOfUtc, cancellationToken);

    private async Task<SlaPredictionResponse> PredictInternalAsync(
        Ticket ticket,
        DateTime asOfUtc,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(ticket);
        ticket.EnsureOpenTicketProductionEligibility("SlaRisk", asOfUtc);

        var slaHours = ticket.Client?.MaxHeuresTraitementTicket
            ?? throw new MlPredictionException(
                "SlaRisk",
                "La configuration SLA de l'entreprise est absente.",
                ticket.Id);
        if (slaHours <= 0m)
        {
            throw new MlPredictionException(
                "SlaRisk",
                "La durée SLA configurée doit être strictement positive.",
                ticket.Id);
        }

        var slaDeadline = FeatureCalculator.GetSlaDeadline(ticket.DateCreation, slaHours);
        if (FeatureCalculator.IsAlreadyOverdue(asOfUtc, slaDeadline))
        {
            var overdueTemporalFeatures = FeatureCalculator.GetSlaRiskTemporalFeatures(
                ticket.DateCreation,
                asOfUtc,
                slaHours);
            _logger.LogInformation(
                "Ticket {TicketId} already exceeded its SLA at {SlaDeadline}; no future-risk model score was produced.",
                ticket.Id,
                slaDeadline);

            return new SlaPredictionResponse
            {
                StatutPrediction = SlaPredictionStatuses.AlreadyOverdue,
                ProbabiliteDepassement = null,
                IntervalleProbabilite = null,
                HeuresRestantes = 0f,
                AsOfUtc = asOfUtc,
                AgeMinutes = overdueTemporalFeatures.AgeMinutes,
                ElapsedSlaRatio = overdueTemporalFeatures.ElapsedSlaRatio,
                RemainingSlaMinutes = overdueTemporalFeatures.RemainingSlaMinutes
            };
        }

        if (!SlaPredictionDomain.Supports(slaHours))
        {
            var outOfDomainTemporalFeatures = FeatureCalculator.GetSlaRiskTemporalFeatures(
                ticket.DateCreation,
                asOfUtc,
                slaHours);
            _logger.LogInformation(
                "Ticket {TicketId} has SLA duration {SlaHours}h outside the supported SlaRisk domain [{MinimumSlaHours}, {MaximumSlaHours}]h; no probability was produced.",
                ticket.Id,
                slaHours,
                SlaPredictionDomain.MinimumSlaHours,
                SlaPredictionDomain.MaximumSlaHours);

            return new SlaPredictionResponse
            {
                StatutPrediction = SlaPredictionStatuses.OutOfDomain,
                ProbabiliteDepassement = null,
                IntervalleProbabilite = null,
                HeuresRestantes = (float)CalculateHeuresRestantes(
                    ticket.DateCreation,
                    (double)slaHours,
                    asOfUtc),
                AsOfUtc = asOfUtc,
                AgeMinutes = outOfDomainTemporalFeatures.AgeMinutes,
                ElapsedSlaRatio = outOfDomainTemporalFeatures.ElapsedSlaRatio,
                RemainingSlaMinutes = outOfDomainTemporalFeatures.RemainingSlaMinutes
            };
        }

        var agentMetrics = cancellationToken.CanBeCanceled
            ? await _agentMetricsProvider
                .GetMetricsAsync(ticket.AgentPrincipalId, asOfUtc, ticket.Id, cancellationToken)
                .ConfigureAwait(false)
            : await _agentMetricsProvider
                .GetMetricsAsync(ticket.AgentPrincipalId, asOfUtc, ticket.Id)
                .ConfigureAwait(false);
        var collaboratorMetrics = cancellationToken.CanBeCanceled
            ? await _collaboratorMetricsProvider
                .GetMetricsAsync(
                    ticket.Collaborateurs?.Select(c => c.AgentId) ?? Enumerable.Empty<int>(),
                    asOfUtc,
                    cancellationToken)
                .ConfigureAwait(false)
            : await _collaboratorMetricsProvider
                .GetMetricsAsync(ticket.Collaborateurs?.Select(c => c.AgentId) ?? Enumerable.Empty<int>(), asOfUtc)
                .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var features = _featureBuilder.BuildFrom(ticket, new SlaRiskFeatureContext(agentMetrics, collaboratorMetrics, asOfUtc));
        cancellationToken.ThrowIfCancellationRequested();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            if (!_modelGenerationRuntime.IsModelAvailable("SlaRisk"))
            {
                throw new MlModelNotFoundException("SlaRisk", "Pool");
            }

            var result = _modelGenerationRuntime.Predict<SlaRiskData, SlaRiskPrediction>("SlaRisk", features);
            cancellationToken.ThrowIfCancellationRequested();

            var response = BuildResponse(
                ticket,
                result.Prediction,
                features,
                asOfUtc,
                result.Metadata,
                result.GenerationId);

            sw.Stop();
            _modelGenerationRuntime.RecordInference("SlaRisk", false, sw.Elapsed.TotalMilliseconds);

            _logger.LogInformation(
                "Prediction SLA pour ticket {TicketId}: risque {Probabilite:P0} ({Niveau})",
                ticket.Id,
                response.ProbabiliteDepassement,
                response.NiveauRisque);

            return response;
        }
        catch (Exception ex) when (ex is not MlPredictionException
            and not PredictionNotApplicableException
            and not MlModelNotFoundException
            and not MlFeatureSchemaMismatchException
            and not MlTrainingException
            and not OperationCanceledException)
        {
            _logger.LogError(
                ex,
                "Erreur lors de la prediction SLA du ticket {TicketId}",
                ticket.Id);

            throw new MlPredictionException("SlaRisk", ex.Message, ticket.Id, ex);
        }
    }

    internal SlaPredictionResponse BuildResponse(
        Ticket ticket,
        SlaRiskPrediction prediction,
        SlaRiskData features,
        DateTime asOfUtc,
        ModelMetadata modelMetadata,
        string generationId)
    {
        var validatedMetadata = modelMetadata ?? throw new ArgumentNullException(nameof(modelMetadata));
        var probabilite = prediction.ProbabiliteDepassement;
        if (!float.IsFinite(probabilite) || probabilite is < 0f or > 1f)
        {
            throw new MlPredictionException(
                "SlaRisk",
                "Le modèle a retourné une probabilité de dépassement SLA invalide.",
                ticket.Id);
        }

        var maxHeures = features.MaxHeuresTraitementTicket;
        var heuresRestantes = CalculateHeuresRestantes(
            ticket.DateCreation,
            maxHeures,
            asOfUtc);
        var elapsedHours = Math.Max(0d, (asOfUtc - ticket.DateCreation).TotalHours);

        var niveau = probabilite switch
        {
            < 0.25f => NiveauRisque.Faible,
            < 0.50f => NiveauRisque.Modere,
            < 0.75f => NiveauRisque.Eleve,
            _ => NiveauRisque.Critique
        };

        // Phase 2.2 — FacteursInfluents en deux couches documentees :
        // Couche 1 : importance GLOBALE du modele (TopFeatures/PFI calcule a l'entrainement)
        //            — quelles features comptent le plus pour le modele SlaRisk sur tout le dataset.
        // Couche 2 : explication LOCALE approximative pour CE ticket
        //            — comparaison aux valeurs seuils observees comme risquees.
        var binaryMetrics = validatedMetadata.Report?.BinaryMetrics;
        var facteurs = _explanationService
            .Explain(features, validatedMetadata.Report?.TopFeatures, probabilite, (float)elapsedHours)
            .ToList();

        if (facteurs.Count == 0)
            facteurs.Add("Indicateurs dans les normes");

        // Confiance modele (Phase 6 style)
        var finalConfidence = ComputeBinaryConfidence(probabilite, binaryMetrics);

        var interval = _uncertaintyCalculator.CalculateProbabilityInterval(probabilite, validatedMetadata);

        var decisionThreshold = validatedMetadata.DecisionThreshold;
        if (!decisionThreshold.HasValue)
        {
            _logger.LogError("Metadata DecisionThreshold absente pour SlaRisk.");
            throw new MlPredictionException(
                "SlaRisk",
                "La metadata SlaRisk est absente ou ne publie aucun DecisionThreshold certifie.",
                ticket.Id);
        }

        var threshold = decisionThreshold.GetValueOrDefault();
        if (!double.IsFinite(threshold) || threshold is <= 0d or >= 1d)
        {
            _logger.LogError(
                "Metadata DecisionThreshold invalide pour SlaRisk: {Value}.",
                threshold);
            throw new MlPredictionException(
                "SlaRisk",
                "La metadata SlaRisk publie un DecisionThreshold invalide.",
                ticket.Id);
        }

        return new SlaPredictionResponse
        {
            StatutPrediction = SlaPredictionStatuses.FutureBreachRisk,
            ProbabiliteDepassement = probabilite,
            IntervalleProbabilite = interval,
            NiveauRisque = niveau,
            HeuresRestantes = (float)heuresRestantes,
            AsOfUtc = asOfUtc,
            AgeMinutes = features.AgeMinutes,
            ElapsedSlaRatio = features.ElapsedSlaRatio,
            RemainingSlaMinutes = features.RemainingSlaMinutes,
            FacteursInfluents = facteurs,
            Confiance = finalConfidence,
            FromCache = false,
            SlaDepassePredite = probabilite >= (float)threshold,
            ModelGenerationId = generationId,
            ModelVersion = validatedMetadata.Version,
            ModelArtifactHash = validatedMetadata.FileHashSha256,
            ModelMetadataHash = validatedMetadata.MetadataSHA256
        };
    }

    /// <summary>
    /// Calcule le temps SLA restant en bornant les valeurs invalides et dépassées.
    /// </summary>
    public static double CalculateHeuresRestantes(
        DateTime dateCreation,
        double maxHeures,
        DateTime maintenantUtc)
    {
        if (maxHeures <= 0)
            return 0;

        var elapsedHours = Math.Max(0d, (maintenantUtc - dateCreation).TotalHours);
        return Math.Max(0d, maxHeures - elapsedHours);
    }

    private PredictionConfidence ComputeBinaryConfidence(float probability, BinaryMetricsReport? binaryMetrics)
    {
        var certainty = Math.Abs(probability - 0.5f) * 2f;
        certainty = Math.Clamp(certainty, 0f, 1f);

        var qualityScore = binaryMetrics is null
            ? 0.5f
            : (float)Math.Clamp(
                (binaryMetrics.AreaUnderRocCurve * 0.6) + (binaryMetrics.F1Score * 0.4),
                0d,
                1d);

        var blendedScore = (qualityScore * 0.65f) + (certainty * 0.35f);

        return blendedScore switch
        {
            >= 0.80f => PredictionConfidence.Elevee,
            >= 0.55f => PredictionConfidence.Moyenne,
            _ => PredictionConfidence.Faible
        };
    }
}