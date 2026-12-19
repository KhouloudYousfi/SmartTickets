using System.Security.Cryptography;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.ML;
using Moq;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.ML.Caching;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Data.Models;
using SmartTickets.ML.Features;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Predictions;
using SmartTickets.ML.Ranking.Engine;
using SmartTickets.ML.Ranking.Models;
using SmartTickets.ML.Ranking.Services;
using SmartTickets.ML.Services;
using SmartTickets.ML.Training.Pipelines;
using Xunit.Abstractions;

namespace SmartTickets.Tests.ML;

public sealed class RealModelInferenceContractTests
{
    private readonly ITestOutputHelper _output;

    public RealModelInferenceContractTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public async Task SyntheticModelsProduceRealPredictionsConsumedByTopsis()
    {
        var temporaryRoot = Path.Combine(Path.GetTempPath(), $"smarttickets-inference-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temporaryRoot);
        try
        {
            var modelContext = PredictionEnginePoolRefreshIntegrationTests.CreateMlContext();
            var testOptions = PredictionEnginePoolRefreshIntegrationTests.CreateTestOptions();
            var slaRows = PredictionEnginePoolRefreshIntegrationTests.CreateSlaRiskRows(invertLabel: false);
            var slaData = modelContext.Data.LoadFromEnumerable(slaRows);
            var slaModel = new SlaRiskPipeline(Options.Create(testOptions))
                .BuildPipeline(modelContext)
                .Fit(slaData);
            var slaSource = PredictionEnginePoolRefreshIntegrationTests.SaveModel(
                modelContext,
                slaModel,
                slaData.Schema,
                Path.Combine(temporaryRoot, "source", "SlaRisk"),
                "model.zip");

            var satisfactionRows = PredictionEnginePoolRefreshIntegrationTests.CreateSatisfactionRows(3.5f);
            var satisfactionData = modelContext.Data.LoadFromEnumerable(satisfactionRows);
            var satisfactionModel = new SatisfactionPipeline(Options.Create(testOptions))
                .BuildPipeline(modelContext)
                .Fit(satisfactionData);
            var satisfactionSource = PredictionEnginePoolRefreshIntegrationTests.SaveModel(
                modelContext,
                satisfactionModel,
                satisfactionData.Schema,
                Path.Combine(temporaryRoot, "source", "Satisfaction"),
                "model.zip");

            var modelsPath = Path.Combine(temporaryRoot, "Models");
            var slaTarget = Path.Combine(modelsPath, "SlaRisk");
            var satisfactionTarget = Path.Combine(modelsPath, "Satisfaction");
            Directory.CreateDirectory(modelsPath);
            var slaStage = await PredictionEnginePoolRefreshIntegrationTests.PreparePublicationAsync(
                temporaryRoot,
                "SlaRisk",
                slaSource,
                slaTarget,
                version: 1,
                slaRows.Length,
                SlaRiskPipeline.FinalFeatureNames,
                typeof(SlaRiskData));
            var satisfactionStage = await PredictionEnginePoolRefreshIntegrationTests.PreparePublicationAsync(
                temporaryRoot,
                "Satisfaction",
                satisfactionSource,
                satisfactionTarget,
                version: 1,
                satisfactionRows.Length,
                SatisfactionPipeline.FinalFeatureNames,
                typeof(SatisfactionData));
            Directory.Move(slaStage, slaTarget);
            Directory.Move(satisfactionStage, satisfactionTarget);

            var slaPath = Path.Combine(slaTarget, "model.zip");
            var satisfactionPath = Path.Combine(satisfactionTarget, "model.zip");
            var slaHash = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(slaPath)));
            var satisfactionHash = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(satisfactionPath)));
            var options = new MlOptions { ModelsBasePath = modelsPath };
            using var modelProvider = new ModelProvider(
                modelContext,
                Options.Create(options),
                NullLogger<ModelProvider>.Instance);
            await modelProvider.InitializeAsync();

            var agentMetrics = new Mock<IAgentMetricsProvider>();
            agentMetrics
                .Setup(provider => provider.GetMetricsAsync(It.IsAny<int?>(), It.IsAny<DateTime>(), It.IsAny<int?>()))
                .ReturnsAsync(AgentMetrics.Default);
            var collaboratorMetrics = new Mock<ICollaboratorMetricsProvider>();
            collaboratorMetrics
                .Setup(provider => provider.GetMetricsAsync(It.IsAny<IEnumerable<int>>(), It.IsAny<DateTime>()))
                .ReturnsAsync(CollaboratorMetrics.Default);
            var historicalMetrics = new Mock<ISatisfactionHistoricalMetricsProvider>();
            historicalMetrics
                .Setup(provider => provider.GetMetricsAsync(
                    It.IsAny<int>(),
                    It.IsAny<int?>(),
                    It.IsAny<int>(),
                    It.IsAny<DateTime>(),
                    It.IsAny<int?>()))
                .ReturnsAsync(SatisfactionHistoricalMetrics.Default);

            var slaService = new SlaPredictionService(
                modelProvider,
                agentMetrics.Object,
                collaboratorMetrics.Object,
                new SlaRiskFeatureBuilder(),
                new SlaRiskExplanationService(),
                NullLogger<SlaPredictionService>.Instance,
                new FastTreePredictionUncertaintyCalculator(modelProvider));
            var satisfactionService = new SatisfactionPredictionService(
                modelProvider,
                agentMetrics.Object,
                historicalMetrics.Object,
                new SatisfactionFeatureBuilder(),
                new SatisfactionExplanationService(),
                NullLogger<SatisfactionPredictionService>.Instance);
            var asOf = new DateTime(2026, 10, 1, 12, 0, 0, DateTimeKind.Utc);
            var tickets = new[]
            {
                OpenTicket(101, asOf.AddHours(-2), TicketPriority.High),
                OpenTicket(102, asOf.AddHours(-1), TicketPriority.Medium)
            };
            var coldStartFeatures = new SatisfactionFeatureBuilder().BuildFrom(
                tickets[0],
                new SatisfactionFeatureContext(
                    AgentMetrics.Default,
                    asOf,
                    SatisfactionHistoricalMetrics.Default));
            Assert.Equal(0f, coldStartFeatures.ClientNombreTicketsPrecedents);
            Assert.Equal(0f, coldStartFeatures.ClientHistoriqueDisponible);
            Assert.Equal(0f, coldStartFeatures.AgentNombreTicketsPrecedents);
            Assert.Equal(0f, coldStartFeatures.AgentHistoriqueDisponible);
            Assert.Equal(0f, coldStartFeatures.CategorieNombreTicketsPrecedents);
            Assert.Equal(0f, coldStartFeatures.CategorieHistoriqueDisponible);

            var sla = await slaService.PredictAtAsync(tickets[0], asOf);
            var satisfaction = await satisfactionService.PredictAtAsync(tickets[0], asOf);

            Assert.True(float.IsFinite(sla.ProbabiliteDepassement!.Value));
            Assert.InRange(sla.ProbabiliteDepassement.Value, 0f, 1f);
            Assert.False(sla.FromCache);
            Assert.True(float.IsFinite(satisfaction.NotePredite));
            Assert.InRange(satisfaction.NotePredite, 1f, 5f);
            Assert.False(satisfaction.FromCache);
            Assert.Null(satisfaction.NoteReelle);
            _output.WriteLine(
                "SlaRisk artifact={0}; sha256={1}; probability={2:R}; status={3}",
                Path.GetFullPath(slaPath),
                slaHash,
                sla.ProbabiliteDepassement.Value,
                sla.StatutPrediction);
            _output.WriteLine(
                "Satisfaction artifact={0}; sha256={1}; predicted={2:R}; actual={3}",
                Path.GetFullPath(satisfactionPath),
                satisfactionHash,
                satisfaction.NotePredite,
                satisfaction.NoteReelle?.ToString() ?? "<null>");

            var metadata = modelProvider.GetMetadata("SlaRisk");
            Assert.NotNull(metadata);
            Assert.Equal(Path.GetFullPath(slaPath), Path.GetFullPath(metadata.ModelPath!));
            Assert.Equal(slaHash, metadata.FileHashSha256);
            Assert.True(metadata.InferenceStats.TotalPredictions > 0);
            Assert.Equal(
                $"{metadata.Version}:{metadata.FileHashSha256}:{metadata.MetadataSHA256}",
                sla.ModelGenerationId);
            Assert.Equal(metadata.Version, sla.ModelVersion);
            Assert.Equal(metadata.FileHashSha256, sla.ModelArtifactHash);
            Assert.Equal(metadata.MetadataSHA256, sla.ModelMetadataHash);
            var satisfactionMetadata = modelProvider.GetMetadata("Satisfaction");
            Assert.NotNull(satisfactionMetadata);
            Assert.Equal(Path.GetFullPath(satisfactionPath), Path.GetFullPath(satisfactionMetadata.ModelPath!));
            Assert.Equal(satisfactionHash, satisfactionMetadata.FileHashSha256);
            Assert.True(satisfactionMetadata.InferenceStats.TotalPredictions > 0);
            Assert.Equal(
                $"{satisfactionMetadata.Version}:{satisfactionMetadata.FileHashSha256}:{satisfactionMetadata.MetadataSHA256}",
                satisfaction.ModelGenerationId);
            Assert.Equal(satisfactionMetadata.Version, satisfaction.ModelVersion);
            Assert.Equal(satisfactionMetadata.FileHashSha256, satisfaction.ModelArtifactHash);
            Assert.Equal(satisfactionMetadata.MetadataSHA256, satisfaction.ModelMetadataHash);

            var ranking = new TopsisRankingService(
                slaService,
                satisfactionService,
                new TopsisEngine(NullLogger<TopsisEngine>.Instance),
                Options.Create(new TopsisWeights()),
                NullLogger<TopsisRankingService>.Instance);
            var ranked = await ranking.RankAsync(tickets, tickets.Length, asOf);

            Assert.Equal(tickets.Length, ranked.Count);
            Assert.All(ranked, result =>
            {
                Assert.True(result.SlaPredictionAvailable);
                Assert.True(result.SatisfactionPredictionAvailable);
                Assert.True(double.IsFinite(result.RisqueSla));
                Assert.InRange(result.RisqueSla, 0d, 1d);
                Assert.True(double.IsFinite(result.Satisfaction));
                Assert.InRange(result.Satisfaction, 1d, 5d);
                Assert.True(double.IsFinite(result.ClosenessCoefficient));
                Assert.InRange(result.ClosenessCoefficient, 0d, 1d);
            });
        }
        finally
        {
            if (Directory.Exists(temporaryRoot))
                Directory.Delete(temporaryRoot, recursive: true);
        }
    }

    private static Ticket OpenTicket(int id, DateTime createdAt, TicketPriority priority) =>
        new()
        {
            Id = id,
            Titre = $"Isolated inference {id}",
            Statut = TicketStatus.Ouvert,
            Priorite = priority,
            DateCreation = createdAt,
            ClientId = 1,
            Client = new Companies
            {
                Id = 1,
                MaxHeuresTraitementTicket = 70m,
                Secteur = "Test"
            },
            CategorieId = 1,
            Intervention = new Intervention { DureeEstimeeMinutes = 60 }
        };
}
