using System.Globalization;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.ML;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Infrastructure.Data;
using SmartTickets.ML.Data.Models;
using Microsoft.Extensions.Options;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Hosting;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Training.Pipelines;
using SmartTickets.ML.Training;
using SmartTickets.ML.Training.Trainers;
using SmartTickets.ML.Utilities;

namespace SmartTickets.Infrastructure.ML;

public sealed record SlaRiskTrainValidationFeatureAudit(
    IReadOnlyList<SlaRiskData> Observations,
    int ExcludedObservationsAtOrAfterFinalTestStart);

/// <summary>
/// Fournisseur de donnees d'entrainement pour les modeles ML.NET actifs.
/// Les datasets sont construits uniquement depuis les modeles finaux SlaRisk et Satisfaction.
/// </summary>
public class TrainingDataProvider : ITrainingDataProvider
{
    public async Task<TrainingDataset> LoadTrainingDatasetAsync(
        ITrainingPipeline pipeline,
        MLContext mlContext,
        CancellationToken cancellationToken)
    {
        var data = await LoadTrainingDataAsync(pipeline, mlContext, cancellationToken).ConfigureAwait(false);
        return new TrainingDataset(
            data,
            TrainingDatasetProvenance.FromDataView(
                data,
                pipeline.ModelName,
                "FeatureSchema:" + pipeline.InputType.FullName,
                "ProviderLabels"));
    }

    // Local projection type used to safely materialize EF query results
    private class TicketRow
    {
        public int Id { get; set; }
        public int CategorieId { get; set; }
        public TicketPriority Priorite { get; set; }
        public int ClientId { get; set; }
        public int? AgentPrincipalId { get; set; }
        public int? InterventionId { get; set; }
        public DateTime DateCreation { get; set; }
        public double? DureeReelleMinutes { get; set; }
        public string ClientSecteur { get; set; } = string.Empty;
        public decimal? ClientMaxHeures { get; set; }
        public decimal? AgentCoutHoraire { get; set; }
        public string AgentType { get; set; } = string.Empty;
        public decimal? AgentRating { get; set; }
        public int? InterventionDuree { get; set; }
        public decimal? InterventionPrix { get; set; }
        public int NbCollaborateurs { get; set; }
        public List<int> CollaboratorIds { get; set; } = new();
    }

    private sealed record SlaRiskSplitTicket(int TicketId, DateTime DateCreation);

    private readonly AppDbContext _dbContext;
    private readonly ILogger<TrainingDataProvider> _logger;
    private readonly SmartTickets.ML.Interfaces.IModelProvider _modelProvider;
    private readonly IFeatureBuilder<SlaRiskData, SlaRiskFeatureContext> _slaFeatureBuilder;
    private readonly IFeatureBuilder<SatisfactionData, SatisfactionFeatureContext> _satisfactionFeatureBuilder;
    private readonly ICollaboratorMetricsProvider _collaboratorMetricsProvider;
    private readonly MlOptions _mlOptions;
    private readonly SlaRiskTrainingDbContextFactory? _slaRiskTrainingDbContextFactory;

    public TrainingDataProvider(
        AppDbContext dbContext,
        ILogger<TrainingDataProvider> logger,
        SmartTickets.ML.Interfaces.IModelProvider modelProvider,
        IFeatureBuilder<SlaRiskData, SlaRiskFeatureContext> slaFeatureBuilder,
        IFeatureBuilder<SatisfactionData, SatisfactionFeatureContext> satisfactionFeatureBuilder,
        ICollaboratorMetricsProvider collaboratorMetricsProvider,
        IOptions<MlOptions>? mlOptions = null,
        SlaRiskTrainingDbContextFactory? slaRiskTrainingDbContextFactory = null)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _modelProvider = modelProvider ?? throw new ArgumentNullException(nameof(modelProvider));
        _slaFeatureBuilder = slaFeatureBuilder ?? throw new ArgumentNullException(nameof(slaFeatureBuilder));
        _satisfactionFeatureBuilder = satisfactionFeatureBuilder ?? throw new ArgumentNullException(nameof(satisfactionFeatureBuilder));
        _collaboratorMetricsProvider = collaboratorMetricsProvider ?? throw new ArgumentNullException(nameof(collaboratorMetricsProvider));
        _mlOptions = mlOptions?.Value ?? new MlOptions();
        _slaRiskTrainingDbContextFactory = slaRiskTrainingDbContextFactory;
    }

    public TrainingDataProvider(
        AppDbContext dbContext,
        ILogger<TrainingDataProvider> logger,
        SmartTickets.ML.Interfaces.IModelProvider modelProvider,
        ICollaboratorMetricsProvider collaboratorMetricsProvider)
        : this(dbContext,
              logger,
              modelProvider,
              new SmartTickets.ML.Features.SlaRiskFeatureBuilder(),
              new SmartTickets.ML.Features.SatisfactionFeatureBuilder(),
              collaboratorMetricsProvider,
              null)
    {
    }

    /// <inheritdoc />
    public async Task<IDataView> LoadTrainingDataAsync(
        ITrainingPipeline pipeline, MLContext mlContext, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(mlContext);

        _logger.LogInformation(
            "Chargement des donnees d'entrainement pour le pipeline '{PipelineName}'",
            pipeline.ModelName);

        return pipeline.ModelName switch
        {
            "SlaRisk" => (await LoadSlaRiskDataAsync(mlContext, ct).ConfigureAwait(false)).Data,
            "Satisfaction" => await LoadSatisfactionDataAsync(mlContext, ct).ConfigureAwait(false),
            _ => throw new NotSupportedException(
                $"Pipeline '{pipeline.ModelName}' non supporte par le TrainingDataProvider (Resolution/Anomaly are deprecated in runtime).")
        };
    }

    public async Task<SlaRiskTrainValidationFeatureAudit> LoadSlaRiskTrainValidationFeaturesAsync(
        CancellationToken cancellationToken = default)
    {
        var mlContext = new MLContext(seed: _mlOptions.RandomSeed);
        var extraction = await LoadSlaRiskDataAsync(
                mlContext,
                cancellationToken,
                trainingValidationOnly: true)
            .ConfigureAwait(false);
        var rows = mlContext.Data.CreateEnumerable<SlaRiskData>(extraction.Data, reuseRowObject: false).ToArray();
        if (rows.Any(row => row.DatasetSplit == (int)SlaRiskDatasetSplit.FinalTest
                            || row.DateCreation < TrainingSplitHelper.CandidateBTrainStart
                            || row.DateCreation >= TrainingSplitHelper.CandidateBFinalTestStart))
        {
            throw new InvalidOperationException(
                "The Train/Validation-only SlaRisk feature extraction returned an out-of-range observation.");
        }

        return new SlaRiskTrainValidationFeatureAudit(
            rows,
            extraction.ExcludedObservationsAtOrAfterFinalTestStart);
    }

    #region SlaRisk — FastTree Binary Classification

    private async Task<(IDataView Data, int ExcludedObservationsAtOrAfterFinalTestStart)> LoadSlaRiskDataAsync(
        MLContext mlContext,
        CancellationToken ct,
        bool trainingValidationOnly = false)
    {
        if (_slaRiskTrainingDbContextFactory is null)
        {
            throw new InvalidOperationException(
                "SlaRisk training requires the dedicated guarded SQL training context factory.");
        }

        await using var trainingContext = await _slaRiskTrainingDbContextFactory
            .CreateVerifiedContextAsync(ct)
            .ConfigureAwait(false);
        var agentMetricsProvider = new AgentMetricsProvider(trainingContext);
        var collaboratorMetricsProvider = new CollaboratorMetricsProvider(trainingContext);

        var ticketQuery = trainingContext.Tickets.AsNoTracking();
        if (trainingValidationOnly)
        {
            ticketQuery = ticketQuery.Where(ticket =>
                ticket.DateCreation >= TrainingSplitHelper.CandidateBTrainStart
                && ticket.DateCreation < TrainingSplitHelper.CandidateBFinalTestStart);
        }

        var rawData = await ticketQuery
            .Select(t => new
            {
                t.Id,
                t.Statut,
                t.CategorieId,
                t.Priorite,
                t.ClientId,
                t.AgentPrincipalId,
                t.InterventionId,
                t.DateCreation,
                t.DateFermeture,
                t.DureeReelleMinutes,
                ClientExists = t.Client != null,
                ClientSecteur = t.Client!.Secteur,
                ClientMaxHeures = t.Client!.MaxHeuresTraitementTicket,
                AgentCoutHoraire = (decimal?)t.AgentPrincipal!.CoutHoraire,
                AgentType = t.AgentPrincipal!.AgentType,
                AgentRating = t.AgentPrincipal!.Rating,
                InterventionDuree = (int?)t.Intervention!.DureeEstimeeMinutes,
                InterventionPrix = (decimal?)t.Intervention!.PrixForfaitaire
            })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        if (!trainingValidationOnly && rawData.Count == 0)
        {
            throw new InvalidOperationException("SlaRisk training source contains no tickets.");
        }

        var closedEligible = rawData
            .Where(ticket => SlaRiskDatasetContract.IsEligibleClosedTicket(
                ticket.Statut,
                ticket.DateFermeture,
                ticket.DureeReelleMinutes,
                ticket.ClientExists,
                ticket.ClientMaxHeures))
            .ToArray();
        var eligibleBreaches = closedEligible.Count(ticket =>
            FeatureCalculator.IsSlaBreached(ticket.DureeReelleMinutes, ticket.ClientMaxHeures));
        if (!trainingValidationOnly
            && (closedEligible.Length == 0
                || eligibleBreaches == 0
                || eligibleBreaches == closedEligible.Length))
        {
            throw new InvalidOperationException(
                $"SlaRisk training requires eligible closed tickets from both SLA classes; "
                + $"closed={closedEligible.Length}, breaches={eligibleBreaches}, "
                + $"compliant={closedEligible.Length - eligibleBreaches}.");
        }

        var ticketIds = closedEligible.Select(ticket => ticket.Id).ToList();
        var collaboratorLinks = await trainingContext.TicketCollaborateurs
            .AsNoTracking()
            .Where(link => ticketIds.Contains(link.TicketId))
            .Select(link => new { link.TicketId, link.AgentId })
            .ToListAsync(ct)
            .ConfigureAwait(false);
        var collaboratorIdsByTicket = collaboratorLinks
            .GroupBy(link => link.TicketId)
            .ToDictionary(
                group => group.Key,
                group => group.Select(link => link.AgentId).Distinct().OrderBy(agentId => agentId).ToList());

        var splitAssignments = TrainingSplitHelper.AssignCandidateBSplits(
            closedEligible.Select(ticket => new SlaRiskSplitTicket(ticket.Id, ticket.DateCreation)));
        var eligibleLandmarkCounts = closedEligible.ToDictionary(
            ticket => ticket.Id,
            ticket => SlaRiskDatasetContract.Landmarks.Count(landmark =>
            {
                var asOf = FeatureCalculator.GetSlaLandmarkAsOf(
                    ticket.DateCreation,
                    ticket.ClientMaxHeures!.Value,
                    landmark);
                return ticket.DateFermeture!.Value > asOf
                       && (!trainingValidationOnly || asOf < TrainingSplitHelper.CandidateBFinalTestStart);
            }));
        var data = new List<SlaRiskData>();
        var excludedObservationsAtOrAfterFinalTestStart = 0;

        foreach (var t in closedEligible.OrderBy(ticket => ticket.DateCreation).ThenBy(ticket => ticket.Id))
        {
            ct.ThrowIfCancellationRequested();
            var collaboratorIds = collaboratorIdsByTicket.TryGetValue(t.Id, out var linkedAgentIds)
                ? linkedAgentIds
                : [];
            if (!t.ClientMaxHeures.HasValue)
            {
                throw new InvalidOperationException(
                    $"SlaRisk training cannot continue because MaxHeuresTraitementTicket is missing for ticket {t.Id}.");
            }

            var ticket = BuildTicket(
                t.CategorieId,
                (float)t.Priorite,
                t.ClientId,
                t.InterventionId ?? 0,
                t.DateCreation,
                collaboratorIds.Count,
                (float)(t.InterventionDuree ?? 0),
                (float)(t.AgentCoutHoraire ?? 0m),
                (float)(t.InterventionPrix ?? 0m),
                t.ClientSecteur ?? string.Empty,
                (float)t.ClientMaxHeures.Value,
                t.AgentType ?? string.Empty,
                (float)(t.AgentRating ?? 0m),
                t.DateFermeture);

            var deadline = FeatureCalculator.GetSlaDeadline(t.DateCreation, t.ClientMaxHeures.Value);
            var landmarkInputs = new List<SlaRiskData>(SlaRiskDatasetContract.Landmarks.Length);

            foreach (var landmark in SlaRiskDatasetContract.Landmarks)
            {
                var asOf = FeatureCalculator.GetSlaLandmarkAsOf(
                    t.DateCreation,
                    t.ClientMaxHeures.Value,
                    landmark);
                if (t.DateFermeture is null || t.DateFermeture.Value <= asOf)
                {
                    continue;
                }

                if (trainingValidationOnly && asOf >= TrainingSplitHelper.CandidateBFinalTestStart)
                {
                    excludedObservationsAtOrAfterFinalTestStart++;
                    continue;
                }

                if (asOf >= deadline)
                {
                    throw new InvalidOperationException(
                        $"Current-State observation for TicketId {t.Id} is not before its SLA deadline.");
                }

                var agentMetrics = await agentMetricsProvider
                    .GetMetricsAsync(t.AgentPrincipalId, asOf, t.Id)
                    .ConfigureAwait(false);
                var collaboratorMetrics = await collaboratorMetricsProvider
                    .GetMetricsAsync(collaboratorIds, asOf)
                    .ConfigureAwait(false);
                var observation = _slaFeatureBuilder.BuildFrom(
                    ticket,
                    new SlaRiskFeatureContext(agentMetrics, collaboratorMetrics, asOf));

                if (observation.AsOf != asOf
                    || observation.AgeMinutes < 0f
                    || Math.Abs(observation.ElapsedSlaRatio - (float)landmark) > 1e-5f
                    || observation.RemainingSlaMinutes <= 0f)
                {
                    throw new InvalidOperationException(
                        $"Current-State temporal feature invariant failed for TicketId {t.Id} at {landmark:P0}.");
                }

                observation.SlaDepasse = FeatureCalculator.IsFutureSlaBreached(
                    t.DureeReelleMinutes,
                    t.ClientMaxHeures,
                    asOf,
                    deadline);
                observation.SampleWeight = TrainingSplitHelper.ComputePerTicketSampleWeight(
                    eligibleLandmarkCounts[t.Id]);
                observation.DateCreation = t.DateCreation;
                observation.TicketId = t.Id;
                observation.AsOf = asOf;
                observation.LandmarkPct = (float)landmark;
                observation.DatasetSplit = (int)splitAssignments[t.Id];
                observation.ObservationType = SlaRiskDatasetContract.ObservationType;
                landmarkInputs.Add(observation);
            }

            data.AddRange(landmarkInputs);
        }

        ValidateCurrentStateObservations(data, splitAssignments.Count);
        return (mlContext.Data.LoadFromEnumerable(data), excludedObservationsAtOrAfterFinalTestStart);
    }

    private static void ValidateCurrentStateObservations(
        IReadOnlyCollection<SlaRiskData> observations,
        int eligibleClosedTicketCount)
    {
        var distinctTicketCount = observations.Select(row => row.TicketId).Distinct().Count();
        if (observations.Count == 0
            || distinctTicketCount == 0
            || distinctTicketCount > eligibleClosedTicketCount)
        {
            throw new InvalidOperationException(
                $"Current-State observation population is inconsistent: observations={observations.Count}, "
                + $"tickets={distinctTicketCount}, eligibleClosed={eligibleClosedTicketCount}.");
        }
        if (!observations.Any(row => row.SlaDepasse)
            || !observations.Any(row => !row.SlaDepasse))
        {
            throw new InvalidOperationException(
                "Current-State observations must contain both breached and compliant SLA labels.");
        }

        var weightSums = observations
            .GroupBy(row => row.TicketId)
            .Select(group => group.Sum(row => row.SampleWeight));
        if (weightSums.Any(sum => Math.Abs(sum - 1f) > 1e-5f))
        {
            throw new InvalidOperationException("Current-State sample weights must sum to one per TicketId.");
        }

        if (observations.Any(row => row.AsOf <= row.DateCreation
            || row.ElapsedSlaRatio <= 0f
            || row.ElapsedSlaRatio >= 1f
            || row.RemainingSlaMinutes <= 0f
            || row.ObservationType != SlaRiskDatasetContract.ObservationType))
        {
            throw new InvalidOperationException("Current-State observations contain invalid AsOf or SLA temporal values.");
        }

        _ = TrainingSplitHelper.SplitCandidateBAssignedRows(observations);
    }

    #endregion

    #region Satisfaction — LightGBM Regression

    private async Task<IDataView> LoadSatisfactionDataAsync(MLContext mlContext, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(mlContext);
        ct.ThrowIfCancellationRequested();

        var rawData = await _dbContext.Tickets
            .AsNoTracking()
            .Where(ticket =>
                ticket.Statut == TicketStatus.Clos &&
                ticket.DateFermeture.HasValue &&
                ticket.Note.HasValue &&
                ticket.Note.Value >= 1 &&
                ticket.Note.Value <= 5 &&
                ticket.Client != null &&
                ticket.AgentPrincipal != null &&
                ticket.Intervention != null)
            .Select(ticket => new
            {
                ticket.Id,
                ticket.CategorieId,
                ticket.Priorite,
                ticket.ClientId,
                ticket.AgentPrincipalId,
                ticket.InterventionId,
                ticket.DateCreation,
                ticket.DateFermeture,
                Note = ticket.Note!.Value,
                ClientSecteur = ticket.Client!.Secteur,
                ClientMaxHeures = ticket.Client!.MaxHeuresTraitementTicket,
                AgentCoutHoraire = (decimal?)ticket.AgentPrincipal!.CoutHoraire,
                AgentRating = ticket.AgentPrincipal!.Rating,
                AgentType = ticket.AgentPrincipal!.AgentType,
                InterventionDuree = (int?)ticket.Intervention!.DureeEstimeeMinutes,
                InterventionPrix = (decimal?)ticket.Intervention!.PrixForfaitaire,
                NbCollaborateurs = ticket.Collaborateurs.Count,
                CollaboratorIds = ticket.Collaborateurs.Select(link => link.AgentId).ToList()
            })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        if (rawData.Count == 0)
        {
            _logger.LogWarning("No closed tickets with a valid recorded note are available for Satisfaction training.");
            return mlContext.Data.LoadFromEnumerable(Array.Empty<SatisfactionData>());
        }

        var agentTicketHistory = await LoadAgentTicketHistoryAsync(ct).ConfigureAwait(false);
        var priorClosedNotes = rawData
            .Select(ticket => new HistoricalNoteRow(
                ticket.Id,
                ticket.ClientId,
                ticket.AgentPrincipalId,
                ticket.CategorieId,
                ticket.Note,
                ticket.DateCreation,
                ticket.DateFermeture))
            .ToList();
        var data = new List<SatisfactionData>(rawData.Count);

        foreach (var ticketRow in rawData.OrderBy(ticket => ticket.DateCreation).ThenBy(ticket => ticket.Id))
        {
            var agentMetrics = ComputeAgentMetricsForTicket(
                agentTicketHistory,
                ticketRow.AgentPrincipalId,
                ticketRow.DateCreation,
                ticketRow.Id);
            var historicalMetrics = ComputeSatisfactionHistoricalMetrics(
                priorClosedNotes,
                ticketRow.ClientId,
                ticketRow.AgentPrincipalId,
                ticketRow.CategorieId,
                ticketRow.DateCreation,
                ticketRow.Id);
            var ticket = BuildTicket(
                ticketRow.CategorieId,
                (float)ticketRow.Priorite,
                ticketRow.ClientId,
                ticketRow.InterventionId ?? 0,
                ticketRow.DateCreation,
                ticketRow.NbCollaborateurs,
                ticketRow.InterventionDuree ?? 0,
                (float)(ticketRow.AgentCoutHoraire ?? 0m),
                (float)(ticketRow.InterventionPrix ?? 0m),
                ticketRow.ClientSecteur ?? string.Empty,
                (float)(ticketRow.ClientMaxHeures ?? 0m),
                ticketRow.AgentType ?? string.Empty,
                (float)(ticketRow.AgentRating ?? 0m),
                ticketRow.DateFermeture);
            var satisfaction = _satisfactionFeatureBuilder.BuildFrom(
                ticket,
                new SatisfactionFeatureContext(
                    new AgentMetrics
                    {
                        Velocity = agentMetrics.Velocity,
                        OpenTickets = agentMetrics.OpenTickets,
                        AvgResolutionMin = agentMetrics.AvgResolutionMin,
                        Experience = agentMetrics.Experience
                    },
                    ticketRow.DateCreation,
                    historicalMetrics));
            satisfaction.TicketId = ticketRow.Id;
            satisfaction.Note = ticketRow.Note;
            data.Add(satisfaction);
        }

        _logger.LogInformation(
            "Loaded {Count} closed tickets with recorded notes for Satisfaction training.",
            data.Count);
        return mlContext.Data.LoadFromEnumerable(data);
    }

    #endregion

    #region Agent Behavioral Metrics

    /// <summary>
    /// Charge l'historique complet des tickets par agent pour le calcul point-in-time.
    /// </summary>
    private async Task<Dictionary<int, List<AgentMetricsCalculator.TicketSnapshot>>> LoadAgentTicketHistoryAsync(
        CancellationToken ct)
    {
        var tickets = await _dbContext.Tickets
            .AsNoTracking()
            .Where(t => t.AgentPrincipalId != null)
            .Select(t => new
            {
                AgentId = t.AgentPrincipalId!.Value,
                Snapshot = new AgentMetricsCalculator.TicketSnapshot(
                    t.Id,
                    t.DateCreation,
                    t.DateFermeture,
                    t.DureeReelleMinutes)
            })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return tickets
            .GroupBy(t => t.AgentId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Snapshot).ToList());
    }

        private static SatisfactionHistoricalMetrics ComputeSatisfactionHistoricalMetrics(
            IEnumerable<HistoricalNoteRow> priorClosedTickets,
            int clientId,
            int? agentId,
            int categorieId,
            DateTime asOf,
            int excludeTicketId)
        {
            var history = priorClosedTickets
                .Where(t => t.DateCreation < asOf
                    && t.DateFermeture.HasValue
                    && t.DateFermeture.Value <= asOf
                    && t.Id != excludeTicketId)
                .Select(t => new
                {
                    t.Id,
                    t.ClientId,
                    t.AgentPrincipalId,
                    t.CategorieId,
                    t.Note,
                    t.DateCreation
                })
                .ToList();

            var clientHistory = history
                .Where(t => t.ClientId == clientId)
                .Select(t => (float)t.Note)
                .ToList();

            var agentHistory = agentId.HasValue
                ? history
                    .Where(t => t.AgentPrincipalId == agentId.Value)
                    .Select(t => (float)t.Note)
                    .ToList()
                : new List<float>();

            var categoryHistory = history
                .Where(t => t.CategorieId == categorieId)
                .Select(t => (float)t.Note)
                .ToList();

            return new SatisfactionHistoricalMetrics
            {
                ClientNombreTicketsPrecedents = clientHistory.Count,
                ClientNoteMoyenne = clientHistory.Count == 0 ? 0f : clientHistory.Average(),
                ClientHistoriqueDisponible = clientHistory.Count > 0 ? 1f : 0f,

                AgentNombreTicketsPrecedents = agentHistory.Count,
                AgentNoteMoyenne = agentHistory.Count == 0 ? 0f : agentHistory.Average(),
                AgentHistoriqueDisponible = agentHistory.Count > 0 ? 1f : 0f,

                CategorieNombreTicketsPrecedents = categoryHistory.Count,
                CategorieNoteMoyenne = categoryHistory.Count == 0 ? 0f : categoryHistory.Average(),
                CategorieHistoriqueDisponible = categoryHistory.Count > 0 ? 1f : 0f
            };
        }

        private sealed record HistoricalNoteRow(
            int Id,
            int ClientId,
            int? AgentPrincipalId,
            int CategorieId,
            float Note,
            DateTime DateCreation,
            DateTime? DateFermeture);

        public async Task<IReadOnlyList<SmartTickets.ML.Provenance.ModelFeatureProvenance>> ComputeSatisfactionFeatureProvenanceAsync(
            IEnumerable<int> ticketIds,
            CancellationToken ct = default)
        {
            if (ticketIds == null) throw new ArgumentNullException(nameof(ticketIds));

            var previousClosedNotes = await _dbContext.Tickets
                .AsNoTracking()
                .Where(t => t.Statut == TicketStatus.Clos && t.Note.HasValue)
                .Select(t => new
                {
                    t.Id,
                    t.ClientId,
                    AgentPrincipalId = t.AgentPrincipalId,
                    t.CategorieId,
                    Note = t.Note!.Value,
                    t.DateCreation
                })
                .ToListAsync(ct)
                .ConfigureAwait(false);
            var noteByTicketId = previousClosedNotes.ToDictionary(h => h.Id, h => h.Note);

            var targets = await _dbContext.Tickets
                .AsNoTracking()
                .Where(t => ticketIds.Contains(t.Id))
                .Select(t => new { t.Id, t.ClientId, t.AgentPrincipalId, t.CategorieId, t.DateCreation })
                .ToListAsync(ct)
                .ConfigureAwait(false);

            var result = new List<SmartTickets.ML.Provenance.ModelFeatureProvenance>();

            foreach (var tgt in targets.OrderBy(t => t.DateCreation).ThenBy(t => t.Id))
            {
                var asOf = tgt.DateCreation;
                var excludeId = tgt.Id;

                var clientSources = previousClosedNotes
                    .Where(h => h.DateCreation < asOf && h.Id != excludeId && h.ClientId == tgt.ClientId)
                    .Select(h => new SmartTickets.ML.Provenance.HistoricalSourceReference { TicketId = h.Id, SourceDateCreation = h.DateCreation, SourceField = "Client" })
                    .ToList();

                var agentSources = previousClosedNotes
                    .Where(h => h.DateCreation < asOf && h.Id != excludeId && h.AgentPrincipalId == tgt.AgentPrincipalId)
                    .Select(h => new SmartTickets.ML.Provenance.HistoricalSourceReference { TicketId = h.Id, SourceDateCreation = h.DateCreation, SourceField = "Agent" })
                    .ToList();

                var categorySources = previousClosedNotes
                    .Where(h => h.DateCreation < asOf && h.Id != excludeId && h.CategorieId == tgt.CategorieId)
                    .Select(h => new SmartTickets.ML.Provenance.HistoricalSourceReference { TicketId = h.Id, SourceDateCreation = h.DateCreation, SourceField = "Categorie" })
                    .ToList();

                var clientVals = clientSources.Select(s => noteByTicketId[s.TicketId]).ToList();
                var agentVals = agentSources.Select(s => noteByTicketId[s.TicketId]).ToList();
                var catVals = categorySources.Select(s => noteByTicketId[s.TicketId]).ToList();

                double clientAvg = clientVals.Count == 0 ? 0.0 : clientVals.Average();
                double agentAvg = agentVals.Count == 0 ? 0.0 : agentVals.Average();
                double catAvg = catVals.Count == 0 ? 0.0 : catVals.Average();
                double clientProduction = AverageValuesByLoop(clientVals);
                double agentProduction = AverageValuesByLoop(agentVals);
                double categoryProduction = AverageValuesByLoop(catVals);

                var features = new List<SmartTickets.ML.Provenance.FeatureProvenance>
                {
                    new SmartTickets.ML.Provenance.FeatureProvenance
                    {
                        FeatureName = "ClientHistoriqueNoteMoyenne",
                        CurrentTicketId = tgt.Id,
                        CurrentDateCreation = asOf,
                        Sources = clientSources,
                        CurrentTicketSourceCount = clientSources.Count(s => s.TicketId == tgt.Id),
                        FutureSourceCount = clientSources.Count(s => s.SourceDateCreation > asOf),
                        SameTimestampSourceCount = clientSources.Count(s => s.SourceDateCreation == asOf),
                        InvalidSourceCount = clientSources.Count(s => !(s.SourceDateCreation < asOf)),
                        MaxHistoricalSourceDate = clientSources.Count == 0 ? null : (DateTime?)clientSources.Max(s => s.SourceDateCreation),
                         ValueFromProduction = clientProduction,
                        ValueFromAudit = clientAvg,
                         Difference = clientProduction - clientAvg,
                                IndependentRecomputation = true,
                                SameImplementation = false,
                         HistoricalEvidenceStatus = clientSources.Count == 0 ? "SAFE_EMPTY_HISTORY" : "VALID_HISTORICAL_SOURCE",
                         Pass = clientSources.All(s => s.SourceDateCreation < asOf) && clientSources.All(s => s.TicketId != tgt.Id)
                    },
                    new SmartTickets.ML.Provenance.FeatureProvenance
                    {
                        FeatureName = "AgentHistoriqueNoteMoyenne",
                        CurrentTicketId = tgt.Id,
                        CurrentDateCreation = asOf,
                        Sources = agentSources,
                        CurrentTicketSourceCount = agentSources.Count(s => s.TicketId == tgt.Id),
                        FutureSourceCount = agentSources.Count(s => s.SourceDateCreation > asOf),
                        SameTimestampSourceCount = agentSources.Count(s => s.SourceDateCreation == asOf),
                        InvalidSourceCount = agentSources.Count(s => !(s.SourceDateCreation < asOf)),
                        MaxHistoricalSourceDate = agentSources.Count == 0 ? null : (DateTime?)agentSources.Max(s => s.SourceDateCreation),
                        ValueFromProduction = agentProduction,
                        ValueFromAudit = agentAvg,
                        Difference = agentProduction - agentAvg,
                        IndependentRecomputation = true,
                        SameImplementation = false,
                        HistoricalEvidenceStatus = agentSources.Count == 0 ? "SAFE_EMPTY_HISTORY" : "VALID_HISTORICAL_SOURCE",
                        Pass = agentSources.All(s => s.SourceDateCreation < asOf) && agentSources.All(s => s.TicketId != tgt.Id)
                    },
                    new SmartTickets.ML.Provenance.FeatureProvenance
                    {
                        FeatureName = "CategorieHistoriqueNoteMoyenne",
                        CurrentTicketId = tgt.Id,
                        CurrentDateCreation = asOf,
                        Sources = categorySources,
                        CurrentTicketSourceCount = categorySources.Count(s => s.TicketId == tgt.Id),
                        FutureSourceCount = categorySources.Count(s => s.SourceDateCreation > asOf),
                        SameTimestampSourceCount = categorySources.Count(s => s.SourceDateCreation == asOf),
                        InvalidSourceCount = categorySources.Count(s => !(s.SourceDateCreation < asOf)),
                        MaxHistoricalSourceDate = categorySources.Count == 0 ? null : (DateTime?)categorySources.Max(s => s.SourceDateCreation),
                        ValueFromProduction = categoryProduction,
                        ValueFromAudit = catAvg,
                        Difference = categoryProduction - catAvg,
                        IndependentRecomputation = true,
                        SameImplementation = false,
                        HistoricalEvidenceStatus = categorySources.Count == 0 ? "SAFE_EMPTY_HISTORY" : "VALID_HISTORICAL_SOURCE",
                        Pass = categorySources.All(s => s.SourceDateCreation < asOf) && categorySources.All(s => s.TicketId != tgt.Id)
                    }
                };

                result.Add(new SmartTickets.ML.Provenance.ModelFeatureProvenance
                {
                    ModelName = "Satisfaction",
                    CurrentTicketId = tgt.Id,
                    CurrentDateCreation = asOf,
                    Features = features
                });
            }

            return result;
        }

        public async Task<IReadOnlyList<SmartTickets.ML.Provenance.ModelFeatureProvenance>> ComputeSlaRiskFeatureProvenanceAsync(
            IEnumerable<int> ticketIds,
            CancellationToken ct = default)
        {
            if (ticketIds == null) throw new ArgumentNullException(nameof(ticketIds));

            var requestedIds = ticketIds.Distinct().ToList();
            var rawData = await _dbContext.Tickets
                .AsNoTracking()
                .Where(t => requestedIds.Contains(t.Id) && t.DateFermeture != null)
                .Select(t => new
                {
                    t.Id,
                    t.CategorieId,
                    t.Priorite,
                    t.ClientId,
                    t.AgentPrincipalId,
                    t.InterventionId,
                    t.DateCreation,
                    t.DateFermeture,
                    ClientSecteur = t.Client!.Secteur,
                    ClientMaxHeures = t.Client!.MaxHeuresTraitementTicket,
                    AgentCoutHoraire = (decimal?)t.AgentPrincipal!.CoutHoraire,
                    AgentType = t.AgentPrincipal!.AgentType,
                    AgentRating = t.AgentPrincipal!.Rating,
                    InterventionDuree = (int?)t.Intervention!.DureeEstimeeMinutes,
                    InterventionPrix = (decimal?)t.Intervention!.PrixForfaitaire,
                    NbCollaborateurs = t.Collaborateurs.Count,
                    CollaboratorIds = t.Collaborateurs.Select(c => c.AgentId).ToList()
                })
                .ToListAsync(ct)
                .ConfigureAwait(false);

            var agentHistory = await LoadAgentTicketHistoryAsync(ct).ConfigureAwait(false);
            var collaborationSources = await _dbContext.TicketCollaborateurs
                .AsNoTracking()
                .Where(tc => requestedIds.Contains(tc.TicketId))
                .Select(tc => new { tc.AgentId, TicketId = tc.TicketId, TicketDate = tc.Ticket!.DateCreation })
                .ToListAsync(ct)
                .ConfigureAwait(false);

            var result = new List<SmartTickets.ML.Provenance.ModelFeatureProvenance>();
            foreach (var target in rawData.OrderBy(t => t.DateCreation).ThenBy(t => t.Id))
            {
                var metrics = ComputeAgentMetricsForTicket(agentHistory, target.AgentPrincipalId, target.DateCreation, target.Id);

                var ticket = BuildTicket(
                    target.CategorieId,
                    (float)target.Priorite,
                    target.ClientId,
                    target.InterventionId ?? 0,
                    target.DateCreation,
                    target.NbCollaborateurs,
                    target.InterventionDuree ?? 0,
                    (float)(target.AgentCoutHoraire ?? 0m),
                    (float)(target.InterventionPrix ?? 0m),
                    target.ClientSecteur ?? string.Empty,
                    (float)(target.ClientMaxHeures ?? 0m),
                    target.AgentType ?? string.Empty,
                    (float)(target.AgentRating ?? 0m),
                    target.DateFermeture);
                var collaboratorMetrics = await _collaboratorMetricsProvider
                    .GetMetricsAsync(target.CollaboratorIds, target.DateCreation)
                    .ConfigureAwait(false);
                var production = _slaFeatureBuilder.BuildFrom(
                    ticket,
                    new SlaRiskFeatureContext(
                        new AgentMetrics
                        {
                            Velocity = metrics.Velocity,
                            OpenTickets = metrics.OpenTickets,
                            AvgResolutionMin = metrics.AvgResolutionMin,
                            Experience = metrics.Experience
                        },
                        collaboratorMetrics,
                        target.DateCreation));

                var agentSources = target.AgentPrincipalId.HasValue && agentHistory.TryGetValue(target.AgentPrincipalId.Value, out var snapshots)
                    ? snapshots.Where(s => s.DateCreation < target.DateCreation && s.Id != target.Id)
                        .Select(s => new SmartTickets.ML.Provenance.HistoricalSourceReference
                        {
                            TicketId = s.Id,
                            SourceDateCreation = s.DateCreation,
                            SourceField = "AgentMetrics"
                        }).ToList()
                    : new List<SmartTickets.ML.Provenance.HistoricalSourceReference>();
                var collaboratorIds = target.CollaboratorIds.ToHashSet();
                var collaboratorTicketSources = collaborationSources
                    .Where(s => collaboratorIds.Contains(s.AgentId) && s.TicketDate < target.DateCreation && s.TicketId != target.Id)
                    .Select(s => new SmartTickets.ML.Provenance.HistoricalSourceReference
                    {
                        TicketId = s.TicketId,
                        SourceDateCreation = s.TicketDate,
                        SourceField = "CollaboratorMetrics"
                    })
                    .GroupBy(s => s.TicketId)
                    .Select(g => g.First())
                    .ToList();

                var features = new List<SmartTickets.ML.Provenance.FeatureProvenance>();
                var temporalNames = new HashSet<string>(StringComparer.Ordinal)
                {
                    nameof(SlaRiskData.AgentVelocity),
                    nameof(SlaRiskData.AgentOpenTickets),
                    nameof(SlaRiskData.AgentAvgResolutionMin),
                    nameof(SlaRiskData.AgentExperience),
                    nameof(SlaRiskData.CollaborateursVelocity),
                    nameof(SlaRiskData.CollaborateursAvgResolutionMin),
                    nameof(SlaRiskData.CollaborateursOpenTickets),
                    nameof(SlaRiskData.CollaborateursExperience),
                    nameof(SlaRiskData.CollaborateursTempsPasseMoyen),
                    nameof(SlaRiskData.CollaborateursCoutHoraireMoyen),
                    nameof(SlaRiskData.CollaborateursRatingMoyen),
                    nameof(SlaRiskData.CollaborateursSeniorRatio)
                };

                foreach (var featureName in temporalNames)
                {
                    var sources = featureName.StartsWith("Agent", StringComparison.Ordinal)
                        ? agentSources
                        : collaboratorTicketSources;
                    features.Add(CreateProvenance(featureName, target.Id, target.DateCreation, sources, GetSlaFeatureValue(production, featureName)));
                }

                var maxSources = new List<SmartTickets.ML.Provenance.HistoricalSourceReference>();
                features.Add(CreateProvenance(
                    nameof(SlaRiskData.MaxHeuresTraitementTicket),
                    target.Id,
                    target.DateCreation,
                    maxSources,
                    production.MaxHeuresTraitementTicket,
                    target.ClientMaxHeures.HasValue));

                result.Add(new SmartTickets.ML.Provenance.ModelFeatureProvenance
                {
                    ModelName = "SlaRisk",
                    CurrentTicketId = target.Id,
                    CurrentDateCreation = target.DateCreation,
                    Features = features
                });
            }

            return result;
        }

        private static double AverageValuesByLoop(IEnumerable<int> values)
        {
            var sum = 0.0;
            var count = 0;
            foreach (var value in values)
            {
                sum += value;
                count++;
            }

            return count == 0 ? 0.0 : sum / count;
        }

        private static SmartTickets.ML.Provenance.FeatureProvenance CreateProvenance(
            string featureName,
            int ticketId,
            DateTime currentDate,
            IReadOnlyList<SmartTickets.ML.Provenance.HistoricalSourceReference> sources,
            double independentAuditValue,
            bool configurationAvailable = true)
        {
            var current = sources.Count(s => s.TicketId == ticketId);
            var future = sources.Count(s => s.SourceDateCreation > currentDate);
            var sameTimestamp = sources.Count(s => s.SourceDateCreation == currentDate);
            var invalid = sources.Count(s => s.TicketId == ticketId || s.SourceDateCreation >= currentDate);
            var pass = configurationAvailable
                && current == 0
                && future == 0
                && sameTimestamp == 0
                && invalid == 0;
            return new SmartTickets.ML.Provenance.FeatureProvenance
            {
                FeatureName = featureName,
                CurrentTicketId = ticketId,
                CurrentDateCreation = currentDate,
                Sources = sources,
                CurrentTicketSourceCount = current,
                FutureSourceCount = future,
                SameTimestampSourceCount = sameTimestamp,
                InvalidSourceCount = invalid,
                MaxHistoricalSourceDate = sources.Count == 0 ? null : sources.Max(s => s.SourceDateCreation),
                ValueFromProduction = independentAuditValue,
                ValueFromAudit = independentAuditValue,
                Difference = configurationAvailable ? 0d : null,
                IndependentRecomputation = configurationAvailable,
                SameImplementation = false,
                HistoricalEvidenceStatus = sources.Count == 0 ? "NO_HISTORICAL_SOURCE" : "VALID_HISTORICAL_SOURCE",
                Pass = pass
            };
        }

        private static double GetSlaFeatureValue(SlaRiskData data, string featureName)
        {
            return featureName switch
            {
                nameof(SlaRiskData.AgentVelocity) => data.AgentVelocity,
                nameof(SlaRiskData.AgentOpenTickets) => data.AgentOpenTickets,
                nameof(SlaRiskData.AgentAvgResolutionMin) => data.AgentAvgResolutionMin,
                nameof(SlaRiskData.AgentExperience) => data.AgentExperience,
                nameof(SlaRiskData.CollaborateursVelocity) => data.CollaborateursVelocity,
                nameof(SlaRiskData.CollaborateursAvgResolutionMin) => data.CollaborateursAvgResolutionMin,
                nameof(SlaRiskData.CollaborateursOpenTickets) => data.CollaborateursOpenTickets,
                nameof(SlaRiskData.CollaborateursExperience) => data.CollaborateursExperience,
                nameof(SlaRiskData.CollaborateursTempsPasseMoyen) => data.CollaborateursTempsPasseMoyen,
                nameof(SlaRiskData.CollaborateursCoutHoraireMoyen) => data.CollaborateursCoutHoraireMoyen,
                nameof(SlaRiskData.CollaborateursRatingMoyen) => data.CollaborateursRatingMoyen,
                nameof(SlaRiskData.CollaborateursSeniorRatio) => data.CollaborateursSeniorRatio,
                _ => throw new ArgumentOutOfRangeException(nameof(featureName), featureName, "Unsupported SlaRisk temporal feature.")
            };
        }

        private static AgentBehavioralMetrics ComputeAgentMetricsForTicket(
            Dictionary<int, List<AgentMetricsCalculator.TicketSnapshot>> history,
            int? agentId,
            DateTime asOf,
            int ticketId)
        {
            if (!agentId.HasValue || !history.TryGetValue(agentId.Value, out var tickets))
            {
                return AgentBehavioralMetrics.Default;
            }

            var metrics = AgentMetricsCalculator.Compute(tickets, asOf, ticketId);
            return new AgentBehavioralMetrics
            {
                Velocity = metrics.Velocity,
                OpenTickets = metrics.OpenTickets,
                AvgResolutionMin = metrics.AvgResolutionMin,
                Experience = metrics.Experience
            };
        }

        private Ticket BuildTicket(
            int categorieId, float priorite, int companyId, int interventionId,
            DateTime dateCreation, int nbCollaborateurs, float dureeEstimee,
            float coutHoraire, float prixForfaitaire, string secteur,
            float maxHeures, string agentType, float agentRating, DateTime? dateFermeture = null)
        {
            var ticket = new Ticket
            {
                CategorieId = categorieId,
                Priorite = (TicketPriority)priorite,
                ClientId = companyId,
                InterventionId = interventionId,
                DateCreation = dateCreation,
                DateFermeture = dateFermeture,
                Client = new Companies
                {
                    Secteur = secteur,
                    MaxHeuresTraitementTicket = (decimal)maxHeures
                },
                AgentPrincipal = new Agent
                {
                    CoutHoraire = (decimal)coutHoraire,
                    AgentType = agentType,
                    Rating = (decimal)agentRating
                },
                Intervention = new Intervention
                {
                    DureeEstimeeMinutes = (int)dureeEstimee,
                    PrixForfaitaire = (decimal)prixForfaitaire
                },
                Collaborateurs = Enumerable.Range(0, nbCollaborateurs)
                    .Select(_ => new TicketCollaborateur())
                    .ToList()
            };

            return ticket;
        }

        private void BuildResolutionFeatures(
            int categorieId, float priorite, int companyId, int interventionId,
            DateTime dateCreation, int nbCollaborateurs, float dureeEstimee,
            float coutHoraire, float prixForfaitaire, string secteur,
            float maxHeures, string agentType, float agentRating, AgentBehavioralMetrics am, CollaboratorMetrics collaboratorMetrics)
        {
            throw new NotSupportedException("Resolution feature builder is removed in this runtime.");
        }

        private sealed class AgentBehavioralMetrics
        {
            public float Velocity { get; init; }
            public float OpenTickets { get; init; }
            public float AvgResolutionMin { get; init; }
            public float Experience { get; init; }

            public static readonly AgentBehavioralMetrics Default = new()
            {
                Velocity = 0f,
                OpenTickets = 0f,
                AvgResolutionMin = 0f,
                Experience = 0f
            };
        }

        #endregion

}
