using Microsoft.ML;
using Microsoft.Extensions.Logging;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.ML.Data.Models;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.DTOs;
using SmartTickets.ML.Exceptions;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Predictions;
using SmartTickets.ML.Utilities;

namespace SmartTickets.ML.Services;

/// <summary>
/// Service de prediction de la satisfaction client.
/// Utilise le modèle FastForest Regression configuré pour les features de ticket disponibles avant clôture.
///
/// Exigence : l'entite Ticket passee en parametre doit avoir ses navigation
/// properties chargees (Client, AgentPrincipal, Intervention, Collaborateurs, Messages).
/// </summary>
public class SatisfactionPredictionService : ISatisfactionPredictionService
{
    private readonly IModelGenerationRuntime _modelGenerationRuntime;
    private readonly IAgentMetricsProvider _agentMetricsProvider;
    private readonly ISatisfactionHistoricalMetricsProvider _historicalMetricsProvider;
    private readonly IFeatureBuilder<SatisfactionData, SatisfactionFeatureContext> _featureBuilder;
    private readonly IPredictionExplanationService<SatisfactionData> _explanationService;
    private readonly ILogger<SatisfactionPredictionService> _logger;

    /// <summary>
    /// Initialise une nouvelle instance du service.
    /// </summary>
    public SatisfactionPredictionService(
        IModelGenerationRuntime modelGenerationRuntime,
        IAgentMetricsProvider agentMetricsProvider,
        ISatisfactionHistoricalMetricsProvider historicalMetricsProvider,
        IFeatureBuilder<SatisfactionData, SatisfactionFeatureContext> featureBuilder,
        IPredictionExplanationService<SatisfactionData> explanationService,
        ILogger<SatisfactionPredictionService> logger)
    {
        _modelGenerationRuntime = modelGenerationRuntime ?? throw new ArgumentNullException(nameof(modelGenerationRuntime));
        _agentMetricsProvider = agentMetricsProvider ?? throw new ArgumentNullException(nameof(agentMetricsProvider));
        _historicalMetricsProvider = historicalMetricsProvider ?? throw new ArgumentNullException(nameof(historicalMetricsProvider));
        _featureBuilder = featureBuilder ?? throw new ArgumentNullException(nameof(featureBuilder));
        _explanationService = explanationService ?? throw new ArgumentNullException(nameof(explanationService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task<SatisfactionPredictionResponse> PredictAsync(Ticket ticket)
    {
        return await PredictAtAsync(ticket, DateTime.UtcNow).ConfigureAwait(false);
    }

    public async Task<SatisfactionPredictionResponse> PredictAtAsync(Ticket ticket, DateTime asOfUtc)
    {
        return await PredictAtAsync(ticket, asOfUtc, CancellationToken.None).ConfigureAwait(false);
    }

    public async Task<SatisfactionPredictionResponse> PredictAtAsync(
        Ticket ticket,
        DateTime asOfUtc,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        ticket.EnsureOpenTicketProductionEligibility("Satisfaction", asOfUtc);
        cancellationToken.ThrowIfCancellationRequested();

        var agentMetrics = cancellationToken.CanBeCanceled
            ? await _agentMetricsProvider
                .GetMetricsAsync(
                    ticket.AgentPrincipalId,
                    asOfUtc,
                    ticket.Id,
                    cancellationToken)
                .ConfigureAwait(false)
            : await _agentMetricsProvider
                .GetMetricsAsync(ticket.AgentPrincipalId, asOfUtc, ticket.Id)
                .ConfigureAwait(false);
        var historicalMetrics = cancellationToken.CanBeCanceled
            ? await _historicalMetricsProvider
                .GetMetricsAsync(
                    ticket.ClientId,
                    ticket.AgentPrincipalId,
                    ticket.CategorieId,
                    asOfUtc,
                    ticket.Id,
                    cancellationToken)
                .ConfigureAwait(false)
            : await _historicalMetricsProvider
                .GetMetricsAsync(ticket.ClientId, ticket.AgentPrincipalId, ticket.CategorieId, asOfUtc, ticket.Id)
                .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var features = _featureBuilder.BuildFrom(
            ticket,
            new SatisfactionFeatureContext(agentMetrics, asOfUtc, historicalMetrics));
        cancellationToken.ThrowIfCancellationRequested();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            if (!_modelGenerationRuntime.IsModelAvailable("Satisfaction"))
            {
                throw new MlModelNotFoundException("Satisfaction", "Pool");
            }

            var result = _modelGenerationRuntime.Predict<SatisfactionData, SatisfactionPrediction>("Satisfaction", features);
            cancellationToken.ThrowIfCancellationRequested();

            var response = BuildResponse(
                ticket,
                result.Prediction,
                features,
                result.Metadata,
                result.GenerationId);

            sw.Stop();
            _modelGenerationRuntime.RecordInference("Satisfaction", false, sw.Elapsed.TotalMilliseconds);

            _logger.LogInformation(
                "Prediction satisfaction pour ticket {TicketId}: {Note:F1}/5 ({Niveau})",
                ticket.Id,
                response.NotePredite,
                response.Niveau);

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
                "Erreur lors de la prediction de satisfaction du ticket {TicketId}",
                ticket.Id);

            throw new MlPredictionException("Satisfaction", ex.Message, ticket.Id, ex);
        }
    }

    private SatisfactionPredictionResponse BuildResponse(
        Ticket ticket,
        SatisfactionPrediction prediction,
        SatisfactionData features,
        ModelMetadata metadata,
        string generationId)
    {
        if (!float.IsFinite(prediction.NotePredite))
        {
            throw new MlPredictionException(
                "Satisfaction",
                "Le modèle a retourné un score de satisfaction non fini.",
                ticket.Id);
        }

        var noteClamped = Math.Clamp(prediction.NotePredite, 1f, 5f);
        var niveau = MapNiveau(noteClamped);

        // FacteursInfluents en deux couches documentees :
        // Couche 1 : importance GLOBALE du modele (TopFeatures/PFI calcule a l'entrainement)
        //            — quelles features comptent le plus pour le modele Satisfaction sur tout le dataset.
        //            Une feature est citee ici UNIQUEMENT si elle fait partie du Top 5 du modele
        //            ET que sa valeur pour ce ticket s'ecarte significativement d'une reference attendue.
        // Couche 2 : explication LOCALE approximative pour CE ticket
        //            — heuristiques metier (SLA, duree, agent, cout, messages).
        var facteurs = _explanationService
            .Explain(features, metadata.Report?.TopFeatures, noteClamped, 0f)
            .ToList();

        if (facteurs.Count == 0)
            facteurs.Add("Facteurs dans les normes");

        // Indicative, non-calibrated range only; RMSE does not imply per-prediction coverage.
        var rmse = metadata.Report?.RegressionMetrics?.RootMeanSquaredError;
        var margin = rmse is > 0d && double.IsFinite(rmse.Value)
            ? (float)rmse.Value
            : (float?)null;

        return new SatisfactionPredictionResponse
        {
            NotePredite = noteClamped,
            RawNotePredite = prediction.NotePredite,
            Niveau = niveau,
            NoteReelle = null,
            FacteursInfluents = facteurs,
            MinNotePredite = margin.HasValue ? Math.Max(noteClamped - margin.Value, 1f) : null,
            MaxNotePredite = margin.HasValue ? Math.Min(noteClamped + margin.Value, 5f) : null,
            FromCache = false,
            ModelGenerationId = generationId,
            ModelVersion = metadata.Version,
            ModelArtifactHash = metadata.FileHashSha256,
            ModelMetadataHash = metadata.MetadataSHA256
        };
    }

    private static NiveauSatisfaction MapNiveau(float note)
    {
        return note switch
        {
            < 2f => NiveauSatisfaction.TresInsatisfait,
            < 3f => NiveauSatisfaction.Insatisfait,
            < 4f => NiveauSatisfaction.Neutre,
            < 4.5f => NiveauSatisfaction.Satisfait,
            _ => NiveauSatisfaction.TresSatisfait
        };
    }
}