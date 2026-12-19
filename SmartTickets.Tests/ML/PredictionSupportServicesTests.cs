using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.ML;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Data.Models;
using SmartTickets.ML.DTOs;
using SmartTickets.ML.Exceptions;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Predictions;
using SmartTickets.ML.Services;
using Xunit;

namespace SmartTickets.Tests.ML;

public class PredictionSupportServicesTests
{
    [Fact]
    public void SlaRiskExplanationService_IncludesModelAndLocalFactors_WhenAtypicalValuesExist()
    {
        var service = new SlaRiskExplanationService();
        var features = new SlaRiskData
        {
            MaxHeuresTraitementTicket = 24f,
            Priorite = 3f
        };

        var topFeatures = new List<FeatureImportanceEntry>
        {
            new() { FeatureName = "MaxHeuresTraitementTicket", ImportanceScore = 0.65 },
            new() { FeatureName = "Priorite", ImportanceScore = 0.85 }
        };

        var explanations = service.Explain(features, topFeatures, 0.9f, 0.5f);

        Assert.NotEmpty(explanations);
    }

    [Theory]
    [InlineData(1f, false, false)]
    [InlineData(7f, true, false)]
    [InlineData(8f, false, true)]
    [InlineData(0f, false, false)]
    public void SlaRiskExplanationService_ReportsSlaProximityOnlyWhenApplicable(
        float elapsedHours,
        bool expectsProximity,
        bool expectsBreach)
    {
        var service = new SlaRiskExplanationService();
        var features = new SlaRiskData { MaxHeuresTraitementTicket = 8f };

        var explanations = service.Explain(features, null, 0.1f, elapsedHours);

        Assert.Equal(expectsProximity, explanations.Contains("Ticket proche du seuil SLA"));
        Assert.Equal(expectsBreach, explanations.Contains("Seuil SLA depasse"));
    }

    [Fact]
    public async Task SlaPredictionService_RejectsNonOpenTickets_BeforeFeatureConstruction()
    {
        var featureBuilder = new TrackingFeatureBuilder();
        var modelProvider = new StubModelProvider();
        var service = new SlaPredictionService(
            modelProvider,
            new StubAgentMetricsProvider(),
            new StubCollaboratorMetricsProvider(),
            featureBuilder,
            new SlaRiskExplanationService(),
            NullLogger<SlaPredictionService>.Instance,
            new SmartTickets.ML.Services.FastTreePredictionUncertaintyCalculator(modelProvider));

        var ticket = new Ticket { Id = 7, Statut = TicketStatus.Nouveau };

        var ex = await Assert.ThrowsAsync<PredictionNotApplicableException>(() => service.PredictAsync(ticket));

        Assert.Contains("Open tickets (StatutId=4)", ex.Message);
        Assert.Equal(0, featureBuilder.CallCount);
    }

    [Theory]
    [InlineData(60, -60f)]
    public async Task SlaPredictionService_ReturnsAlreadyOverdueAfterDeadlineWithoutScoring(
        int minutesAfterDeadline,
        float expectedRemainingMinutes)
    {
        var featureBuilder = new TrackingFeatureBuilder();
        var modelProvider = new StubModelProvider();
        var agentMetrics = new TrackingAgentMetricsProvider();
        var collaboratorMetrics = new TrackingCollaboratorMetricsProvider();
        var service = CreateSlaPredictionService(
            modelProvider,
            featureBuilder,
            agentMetrics,
            collaboratorMetrics);
        var createdAt = new DateTime(2025, 1, 1, 2, 0, 0, DateTimeKind.Utc);
        var ticket = new Ticket
        {
            Id = 17,
            Statut = TicketStatus.Ouvert,
            DateCreation = createdAt,
            Client = new Companies { MaxHeuresTraitementTicket = 8m }
        };

        var response = await service.PredictAtAsync(
            ticket,
            createdAt.AddHours(8).AddMinutes(minutesAfterDeadline));

        Assert.Equal(SlaPredictionStatuses.AlreadyOverdue, response.StatutPrediction);
        Assert.Null(response.ProbabiliteDepassement);
        Assert.Null(response.IntervalleProbabilite);
        Assert.Equal(expectedRemainingMinutes, response.RemainingSlaMinutes);
        Assert.Equal(createdAt.AddHours(8).AddMinutes(minutesAfterDeadline), response.AsOfUtc);
        Assert.Equal(0, featureBuilder.CallCount);
        Assert.Equal(0, modelProvider.AvailabilityCheckCount);
        Assert.Equal(0, agentMetrics.CallCount);
        Assert.Equal(0, collaboratorMetrics.CallCount);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(24)]
    [InlineData(70)]
    public async Task SlaPredictionService_AttemptsPredictionForSupportedSlaDurations(decimal slaHours)
    {
        var featureBuilder = new TrackingFeatureBuilder();
        var modelProvider = new StubModelProvider(decisionThreshold: 0.5d);
        var agentMetrics = new TrackingAgentMetricsProvider();
        var collaboratorMetrics = new TrackingCollaboratorMetricsProvider();
        var service = CreateSlaPredictionService(
            modelProvider,
            featureBuilder,
            agentMetrics,
            collaboratorMetrics);
        var createdAt = new DateTime(2025, 1, 1, 2, 0, 0, DateTimeKind.Utc);
        var ticket = new Ticket
        {
            Id = 171,
            Statut = TicketStatus.Ouvert,
            DateCreation = createdAt,
            Client = new Companies { MaxHeuresTraitementTicket = slaHours }
        };
        var asOf = createdAt.AddHours(1);

        var response = await service.PredictAtAsync(ticket, asOf);

        Assert.Equal(SlaPredictionStatuses.FutureBreachRisk, response.StatutPrediction);
        Assert.NotNull(response.ProbabiliteDepassement);
        Assert.Equal(asOf, response.AsOfUtc);
        Assert.Equal(1, featureBuilder.CallCount);
        Assert.Equal(1, modelProvider.AvailabilityCheckCount);
        Assert.Equal(1, modelProvider.PredictionCallCount);
        Assert.Equal(1, agentMetrics.CallCount);
        Assert.Equal(1, collaboratorMetrics.CallCount);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3.99)]
    [InlineData(70.01)]
    [InlineData(80)]
    [InlineData(720)]
    [InlineData(1440)]
    [InlineData(2160)]
    public async Task SlaPredictionService_ReturnsOutOfDomainWithoutScoring(decimal slaHours)
    {
        var featureBuilder = new TrackingFeatureBuilder();
        var modelProvider = new StubModelProvider();
        var agentMetrics = new TrackingAgentMetricsProvider();
        var collaboratorMetrics = new TrackingCollaboratorMetricsProvider();
        var service = CreateSlaPredictionService(
            modelProvider,
            featureBuilder,
            agentMetrics,
            collaboratorMetrics);
        var createdAt = new DateTime(2025, 1, 1, 2, 0, 0, DateTimeKind.Utc);
        var ticket = new Ticket
        {
            Id = 171,
            Statut = TicketStatus.Ouvert,
            DateCreation = createdAt,
            Client = new Companies { MaxHeuresTraitementTicket = slaHours }
        };
        var asOf = createdAt.AddHours(1);

        var response = await service.PredictAtAsync(ticket, asOf);

        Assert.Equal(SlaPredictionStatuses.OutOfDomain, response.StatutPrediction);
        Assert.Null(response.ProbabiliteDepassement);
        Assert.Null(response.IntervalleProbabilite);
        Assert.Null(response.NiveauRisque);
        Assert.Equal(asOf, response.AsOfUtc);
        Assert.Equal(0, featureBuilder.CallCount);
        Assert.Equal(0, modelProvider.AvailabilityCheckCount);
        Assert.Equal(0, modelProvider.PredictionCallCount);
        Assert.Equal(0, agentMetrics.CallCount);
        Assert.Equal(0, collaboratorMetrics.CallCount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task SlaPredictionService_RejectsNonPositiveSlaDurations(decimal slaHours)
    {
        var featureBuilder = new TrackingFeatureBuilder();
        var modelProvider = new StubModelProvider();
        var service = CreateSlaPredictionService(
            modelProvider,
            featureBuilder,
            new TrackingAgentMetricsProvider(),
            new TrackingCollaboratorMetricsProvider());
        var ticket = new Ticket
        {
            Id = 172,
            Statut = TicketStatus.Ouvert,
            DateCreation = DateTime.UtcNow.AddMinutes(-30),
            Client = new Companies { MaxHeuresTraitementTicket = slaHours }
        };

        var exception = await Assert.ThrowsAsync<MlPredictionException>(() =>
            service.PredictAtAsync(ticket, DateTime.UtcNow));

        Assert.Contains("strictement positive", exception.Message);
        Assert.Equal(0, featureBuilder.CallCount);
        Assert.Equal(0, modelProvider.AvailabilityCheckCount);
    }

    [Theory]
    [InlineData(-0.1f)]
    [InlineData(1.1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public async Task SlaPredictionService_RejectsInvalidModelProbabilities(float probability)
    {
        var modelProvider = new StubModelProvider(predictedSlaProbability: probability);
        var service = CreateSlaPredictionService(
            modelProvider,
            new TrackingFeatureBuilder(),
            new TrackingAgentMetricsProvider(),
            new TrackingCollaboratorMetricsProvider());
        var createdAt = new DateTime(2025, 1, 1, 2, 0, 0, DateTimeKind.Utc);
        var ticket = new Ticket
        {
            Id = 173,
            Statut = TicketStatus.Ouvert,
            DateCreation = createdAt,
            Client = new Companies { MaxHeuresTraitementTicket = 24m }
        };

        var exception = await Assert.ThrowsAsync<MlPredictionException>(() =>
            service.PredictAtAsync(ticket, createdAt.AddHours(1)));

        Assert.Contains("probabilité", exception.Message);
        Assert.Equal(1, modelProvider.PredictionCallCount);
    }

    [Fact]
    public async Task SlaPredictionService_DoesNotTreatOpenTicketBeforeDeadlineAsAlreadyOverdue()
    {
        var featureBuilder = new TrackingFeatureBuilder();
        var modelProvider = new StubModelProvider(modelAvailable: false);
        var agentMetrics = new TrackingAgentMetricsProvider();
        var collaboratorMetrics = new TrackingCollaboratorMetricsProvider();
        var service = CreateSlaPredictionService(
            modelProvider,
            featureBuilder,
            agentMetrics,
            collaboratorMetrics);
        var createdAt = new DateTime(2025, 1, 1, 2, 0, 0, DateTimeKind.Utc);
        var ticket = new Ticket
        {
            Id = 18,
            Statut = TicketStatus.Ouvert,
            DateCreation = createdAt,
            Client = new Companies { MaxHeuresTraitementTicket = 8m }
        };

        await Assert.ThrowsAsync<MlModelNotFoundException>(() =>
            service.PredictAtAsync(ticket, createdAt.AddHours(7)));

        Assert.Equal(1, featureBuilder.CallCount);
        Assert.Equal(1, modelProvider.AvailabilityCheckCount);
        Assert.Equal(1, agentMetrics.CallCount);
        Assert.Equal(1, collaboratorMetrics.CallCount);
    }

    [Fact]
    public async Task SlaPredictionService_RejectsClosedTicketInsteadOfReturningAlreadyOverdue()
    {
        var featureBuilder = new TrackingFeatureBuilder();
        var modelProvider = new StubModelProvider();
        var service = new SlaPredictionService(
            modelProvider,
            new StubAgentMetricsProvider(),
            new StubCollaboratorMetricsProvider(),
            featureBuilder,
            new SlaRiskExplanationService(),
            NullLogger<SlaPredictionService>.Instance,
            new SmartTickets.ML.Services.FastTreePredictionUncertaintyCalculator(modelProvider));
        var createdAt = new DateTime(2025, 1, 1, 2, 0, 0, DateTimeKind.Utc);
        var ticket = new Ticket
        {
            Id = 19,
            Statut = TicketStatus.Clos,
            DateCreation = createdAt,
            DateFermeture = createdAt.AddDays(2),
            Client = new Companies { MaxHeuresTraitementTicket = 8m }
        };

        await Assert.ThrowsAsync<PredictionNotApplicableException>(() =>
            service.PredictAtAsync(ticket, createdAt.AddDays(3)));

        Assert.Equal(0, featureBuilder.CallCount);
    }

    [Fact]
    public async Task SatisfactionPredictionService_RejectsNonOpenTickets_BeforeRealNoteShortcut()
    {
        var featureBuilder = new TrackingSatisfactionFeatureBuilder();
        var service = new SatisfactionPredictionService(
            new StubModelProvider(),
            new StubAgentMetricsProvider(),
            new StubHistoricalMetricsProvider(),
            featureBuilder,
            new SatisfactionExplanationService(),
            NullLogger<SatisfactionPredictionService>.Instance);

        var ticket = new Ticket
        {
            Id = 11,
            Statut = TicketStatus.Clos,
            Note = 4
        };

        var ex = await Assert.ThrowsAsync<PredictionNotApplicableException>(() => service.PredictAsync(ticket));

        Assert.Contains("Open tickets (StatutId=4)", ex.Message);
        Assert.Equal(0, featureBuilder.CallCount);
    }

    [Fact]
    public async Task SatisfactionPredictionService_PropagatesMissingModelException()
    {
        var service = new SatisfactionPredictionService(
            new StubModelProvider(modelAvailable: false),
            new StubAgentMetricsProvider(),
            new StubHistoricalMetricsProvider(),
            new TrackingSatisfactionFeatureBuilder(),
            new SatisfactionExplanationService(),
            NullLogger<SatisfactionPredictionService>.Instance);
        var ticket = new Ticket
        {
            Id = 103,
            Statut = TicketStatus.Ouvert,
            DateCreation = DateTime.UtcNow.AddHours(-1)
        };

        var exception = await Assert.ThrowsAsync<MlModelNotFoundException>(
            () => service.PredictAsync(ticket));

        Assert.Equal("Satisfaction", exception.ModelName);
    }

    [Theory]
    [MemberData(nameof(SatisfactionModelRuntimeExceptions))]
    public async Task SatisfactionPredictionService_PropagatesModelRuntimeExceptions(Exception modelException)
    {
        var service = new SatisfactionPredictionService(
            new StubModelProvider(predictionException: modelException),
            new StubAgentMetricsProvider(),
            new StubHistoricalMetricsProvider(),
            new TrackingSatisfactionFeatureBuilder(),
            new SatisfactionExplanationService(),
            NullLogger<SatisfactionPredictionService>.Instance);
        var ticket = new Ticket
        {
            Id = 104,
            Statut = TicketStatus.Ouvert,
            DateCreation = DateTime.UtcNow.AddHours(-1)
        };

        var exception = await Assert.ThrowsAnyAsync<Exception>(
            () => service.PredictAsync(ticket));

        Assert.Same(modelException, exception);
    }

    public static IEnumerable<object[]> SatisfactionModelRuntimeExceptions =>
    [
        [new MlFeatureSchemaMismatchException("Satisfaction", 1, 2, @"C:\models\Satisfaction\model.zip")],
        [new MlTrainingException("Satisfaction", "metadata validation failed")]
    ];

    [Fact]
    public async Task SlaPredictionService_ResponseIncludesTheCapturedModelGeneration()
    {
        var modelRuntime = new StubModelProvider(0.5);
        var asOf = new DateTime(2026, 10, 24, 12, 0, 0, DateTimeKind.Utc);
        var service = CreateSlaPredictionService(
            modelRuntime,
            new StubFeatureBuilder(),
            new StubAgentMetricsProvider(),
            new StubCollaboratorMetricsProvider());
        var ticket = new Ticket
        {
            Id = 101,
            Statut = TicketStatus.Ouvert,
            DateCreation = asOf.AddHours(-1),
            Client = new Companies { MaxHeuresTraitementTicket = 24m }
        };

        var response = await service.PredictAtAsync(ticket, asOf);

        Assert.False(response.FromCache);
        Assert.Equal(7, response.ModelVersion);
        Assert.Equal("artifact-hash", response.ModelArtifactHash);
        Assert.Equal("metadata-hash", response.ModelMetadataHash);
        Assert.Equal("7:artifact-hash:metadata-hash", response.ModelGenerationId);
    }

    [Fact]
    public async Task SatisfactionPredictionService_ResponseIncludesTheCapturedModelGeneration()
    {
        var modelRuntime = new StubModelProvider();
        var service = new SatisfactionPredictionService(
            modelRuntime,
            new StubAgentMetricsProvider(),
            new StubHistoricalMetricsProvider(),
            new TrackingSatisfactionFeatureBuilder(),
            new SatisfactionExplanationService(),
            NullLogger<SatisfactionPredictionService>.Instance);
        var ticket = new Ticket
        {
            Id = 102,
            Statut = TicketStatus.Ouvert,
            DateCreation = new DateTime(2026, 10, 24, 11, 0, 0, DateTimeKind.Utc)
        };

        var response = await service.PredictAtAsync(ticket, new DateTime(2026, 10, 24, 12, 0, 0, DateTimeKind.Utc));

        Assert.False(response.FromCache);
        Assert.Equal(7, response.ModelVersion);
        Assert.Equal("artifact-hash", response.ModelArtifactHash);
        Assert.Equal("metadata-hash", response.ModelMetadataHash);
        Assert.Equal("7:artifact-hash:metadata-hash", response.ModelGenerationId);
    }

    [Fact]
    public void SatisfactionPredictionService_DoesNotExposeAnUnverifiedClosedNoteAsActual()
    {
        var service = new SatisfactionPredictionService(
            new StubModelProvider(),
            new StubAgentMetricsProvider(),
            new StubHistoricalMetricsProvider(),
            new TrackingSatisfactionFeatureBuilder(),
            new SatisfactionExplanationService(),
            NullLogger<SatisfactionPredictionService>.Instance);
        var buildResponse = typeof(SatisfactionPredictionService).GetMethod(
            "BuildResponse",
            BindingFlags.Instance | BindingFlags.NonPublic)!;

        var response = (SatisfactionPredictionResponse)buildResponse.Invoke(
            service,
            [
                new Ticket { Id = 12, Statut = TicketStatus.Clos, Note = 5 },
                new SatisfactionPrediction { NotePredite = 6f },
                new SatisfactionData(),
                new ModelMetadata { Name = "Satisfaction" },
                "test-generation"
            ])!;

        Assert.Null(response.NoteReelle);
        Assert.Equal(5f, response.NotePredite);
        Assert.Equal(6f, response.RawNotePredite);
    }

    [Fact]
    public void SlaPredictionService_BuildResponse_AssignsBinaryConfidenceFromModelMetrics()
    {
        var service = CreateSlaPredictionService(0.5);

        var prediction = new SlaRiskPrediction { ProbabiliteDepassement = 0.9f };
        var features = new SlaRiskData
        {
            MaxHeuresTraitementTicket = 24f
        };

        var response = InvokeBuildResponse(service, new Ticket { Id = 42 }, prediction, features, 0.5);

        Assert.Equal(SlaPredictionStatuses.FutureBreachRisk, response.StatutPrediction);
        Assert.Equal(PredictionConfidence.Elevee, response.Confiance);
    }

    [Fact]
    public void SlaPredictionService_BuildResponse_UsesThresholdAtEquality()
    {
        var service = CreateSlaPredictionService(0.5);
        var response = InvokeBuildResponse(
            service,
            new Ticket { Id = 42 },
            new SlaRiskPrediction { ProbabiliteDepassement = 0.5f },
            new SlaRiskData { MaxHeuresTraitementTicket = 24f },
            0.5);

        Assert.True(response.SlaDepassePredite);
    }

    [Fact]
    public void SlaPredictionService_BuildResponse_FailsClosedWhenThresholdIsAbsent()
    {
        var service = CreateSlaPredictionService();

        var exception = Assert.Throws<MlPredictionException>(() => InvokeBuildResponse(
            service,
            new Ticket { Id = 42 },
            new SlaRiskPrediction { ProbabiliteDepassement = 0.5f },
            new SlaRiskData { MaxHeuresTraitementTicket = 24f },
            null));

        Assert.Contains("absente", exception.Message);
    }

    [Theory]
    [InlineData(0d)]
    [InlineData(1d)]
    public void SlaPredictionService_BuildResponse_FailsClosedWhenThresholdIsOutsideOpenUnitInterval(double threshold)
    {
        var service = CreateSlaPredictionService(threshold);

        Assert.Throws<MlPredictionException>(() => InvokeBuildResponse(
            service,
            new Ticket { Id = 42 },
            new SlaRiskPrediction { ProbabiliteDepassement = 0.5f },
            new SlaRiskData { MaxHeuresTraitementTicket = 24f },
            threshold));
    }

    private static SlaPredictionService CreateSlaPredictionService(double? threshold = null)
    {
        var options = new MlOptions();
        if (threshold.HasValue)
        {
            options.SlaRisk.Hyperparameters["DecisionThreshold"] = threshold.Value;
        }

        var modelProvider = new StubModelProvider(threshold);
        return new SlaPredictionService(
            modelProvider,
            new StubAgentMetricsProvider(),
            new StubCollaboratorMetricsProvider(),
            new StubFeatureBuilder(),
            new SlaRiskExplanationService(),
            NullLogger<SlaPredictionService>.Instance,
            new SmartTickets.ML.Services.FastTreePredictionUncertaintyCalculator(modelProvider),
            Options.Create(options));
    }

    private static SlaPredictionService CreateSlaPredictionService(
        StubModelProvider modelProvider,
        IFeatureBuilder<SlaRiskData, SlaRiskFeatureContext> featureBuilder,
        IAgentMetricsProvider agentMetricsProvider,
        ICollaboratorMetricsProvider collaboratorMetricsProvider)
    {
        return new SlaPredictionService(
            modelProvider,
            agentMetricsProvider,
            collaboratorMetricsProvider,
            featureBuilder,
            new SlaRiskExplanationService(),
            NullLogger<SlaPredictionService>.Instance,
            new SmartTickets.ML.Services.FastTreePredictionUncertaintyCalculator(modelProvider));
    }

    private static SlaPredictionResponse InvokeBuildResponse(
        SlaPredictionService service,
        Ticket ticket,
        SlaRiskPrediction prediction,
        SlaRiskData features,
        double? decisionThreshold)
    {
        return service.BuildResponse(
            ticket,
            prediction,
            features,
            DateTime.UtcNow,
            new ModelMetadata
            {
                Name = "SlaRisk",
                Version = 7,
                FileHashSha256 = "artifact-hash",
                MetadataSHA256 = "metadata-hash",
                DecisionThreshold = decisionThreshold,
                Report = new TrainingReport
                {
                    BinaryMetrics = new BinaryMetricsReport
                    {
                        AreaUnderRocCurve = 0.92,
                        F1Score = 0.88
                    }
                }
            },
            "test-generation");
    }

    private sealed class StubModelProvider : IModelProvider, IModelGenerationRuntime
    {
        private readonly double? _decisionThreshold;
        private readonly bool _modelAvailable;
        private readonly Exception? _predictionException;
        private readonly float? _predictedSlaProbability;
        public int AvailabilityCheckCount { get; private set; }
        public int PredictionCallCount { get; private set; }

        public StubModelProvider(
            double? decisionThreshold = null,
            bool modelAvailable = true,
            Exception? predictionException = null,
            float? predictedSlaProbability = null)
        {
            _decisionThreshold = decisionThreshold;
            _modelAvailable = modelAvailable;
            _predictionException = predictionException;
            _predictedSlaProbability = predictedSlaProbability;
        }

        public Task<ITransformer> GetModelAsync(string modelName) => Task.FromResult<ITransformer>(null!);
        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IDisposable> AcquireModelUpdateLockAsync(string modelName, CancellationToken cancellationToken = default)
            => Task.FromResult<IDisposable>(new NoopDisposable());
        public Task<IPreparedModelGeneration> PrepareCandidateAsync(string modelName, string modelPath, CancellationToken cancellationToken = default)
            => Task.FromException<IPreparedModelGeneration>(new NotSupportedException());
        public void ActivateCandidate(IPreparedModelGeneration candidate) => throw new NotSupportedException();
        public ModelPredictionResult<TPrediction> Predict<TInput, TPrediction>(string modelName, TInput input)
            where TInput : class
            where TPrediction : class, new()
        {
            PredictionCallCount++;
            if (_predictionException is not null)
            {
                throw _predictionException;
            }

            var metadata = GetMetadata(modelName)!;
            var prediction = new TPrediction();
            if (prediction is SlaRiskPrediction slaPrediction && _predictedSlaProbability.HasValue)
                slaPrediction.ProbabiliteDepassement = _predictedSlaProbability.Value;

            return new(
                prediction,
                metadata,
                $"{metadata.Version}:{metadata.FileHashSha256}:{metadata.MetadataSHA256}");
        }
        public Task ReloadModelAsync(string modelName) => Task.CompletedTask;
        public bool IsModelAvailable(string modelName)
        {
            AvailabilityCheckCount++;
            return _modelAvailable;
        }

        public ModelMetadata? GetMetadata(string modelName) => new()
        {
            Name = modelName,
            Version = 7,
            FileHashSha256 = "artifact-hash",
            MetadataSHA256 = "metadata-hash",
            Report = new TrainingReport
            {
                BinaryMetrics = new BinaryMetricsReport
                {
                    AreaUnderRocCurve = 0.92,
                    F1Score = 0.88
                }
            },
            DecisionThreshold = _decisionThreshold
        };

        public void RecordInference(string modelName, bool fromCache, double durationMs) { }
    }

    private sealed class NoopDisposable : IDisposable
    {
        public void Dispose() { }
    }

    private sealed class StubAgentMetricsProvider : IAgentMetricsProvider
    {
        public Task<AgentMetrics> GetMetricsAsync(int? agentId, DateTime asOf, int? ticketIdToExclude = null)
            => Task.FromResult(AgentMetrics.Default);
    }

    private sealed class TrackingAgentMetricsProvider : IAgentMetricsProvider
    {
        public int CallCount { get; private set; }

        public Task<AgentMetrics> GetMetricsAsync(int? agentId, DateTime asOf, int? ticketIdToExclude = null)
        {
            CallCount++;
            return Task.FromResult(AgentMetrics.Default);
        }
    }

    private sealed class TrackingCollaboratorMetricsProvider : ICollaboratorMetricsProvider
    {
        public int CallCount { get; private set; }

        public Task<CollaboratorMetrics> GetMetricsAsync(IEnumerable<int> agentIds, DateTime asOf)
        {
            CallCount++;
            return Task.FromResult(CollaboratorMetrics.Default);
        }
    }

    private sealed class StubCollaboratorMetricsProvider : ICollaboratorMetricsProvider
    {
        public Task<CollaboratorMetrics> GetMetricsAsync(IEnumerable<int> agentIds, DateTime asOf)
            => Task.FromResult(CollaboratorMetrics.Default);
    }

    private sealed class StubFeatureBuilder : IFeatureBuilder<SlaRiskData, SlaRiskFeatureContext>
    {
        public SlaRiskData BuildFrom(Ticket ticket, SlaRiskFeatureContext context)
        {
            return new SlaRiskData
            {
                CategorieId = ticket.CategorieId,
                Priorite = (float)ticket.Priorite,
                CompanyId = ticket.ClientId,
                InterventionId = ticket.InterventionId ?? 0,
                DateCreation = ticket.DateCreation
            };
        }
    }

    private sealed class TrackingFeatureBuilder : IFeatureBuilder<SlaRiskData, SlaRiskFeatureContext>
    {
        public int CallCount { get; private set; }

        public SlaRiskData BuildFrom(Ticket ticket, SlaRiskFeatureContext context)
        {
            CallCount++;
            return new SlaRiskData
            {
                CategorieId = ticket.CategorieId,
                Priorite = (float)ticket.Priorite,
                CompanyId = ticket.ClientId,
                DateCreation = ticket.DateCreation
            };
        }
    }

    private sealed class TrackingSatisfactionFeatureBuilder : IFeatureBuilder<SatisfactionData, SatisfactionFeatureContext>
    {
        public int CallCount { get; private set; }

        public SatisfactionData BuildFrom(Ticket ticket, SatisfactionFeatureContext context)
        {
            CallCount++;
            return new SatisfactionData
            {
                CategorieId = ticket.CategorieId,
                Priorite = (float)ticket.Priorite,
                CompanyId = ticket.ClientId,
                DateCreation = ticket.DateCreation
            };
        }
    }

    private sealed class StubHistoricalMetricsProvider : ISatisfactionHistoricalMetricsProvider
    {
        public Task<SatisfactionHistoricalMetrics> GetMetricsAsync(int clientId, int? agentId, int categorieId, DateTime asOf, int? excludeTicketId = null)
            => Task.FromResult(SatisfactionHistoricalMetrics.Default);
    }
}
