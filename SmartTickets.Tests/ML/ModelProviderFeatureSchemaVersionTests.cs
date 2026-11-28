using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.ML;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Caching;
using SmartTickets.ML.Data.Models;
using SmartTickets.ML.Exceptions;
using SmartTickets.ML.Utilities;
using SmartTickets.ML.Provenance;
using SmartTickets.ML.Training.Pipelines;
using Xunit;

namespace SmartTickets.Tests.ML;

public class ModelProviderFeatureSchemaVersionTests
{
    private readonly MLContext _mlContext;

    private static string FindRepositoryRoot()
    {
        var configuredRoot = Environment.GetEnvironmentVariable("SMARTTICKETS_REPO_ROOT");
        if (!string.IsNullOrWhiteSpace(configuredRoot)
            && File.Exists(Path.Combine(configuredRoot, "SmartTickets.sln")))
        {
            return Path.GetFullPath(configuredRoot);
        }

        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var directory = new DirectoryInfo(start);
            while (directory is not null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "SmartTickets.sln")))
                {
                    return directory.FullName;
                }
                directory = directory.Parent;
            }
        }

        throw new DirectoryNotFoundException("SmartTickets repository root was not found.");
    }

    public ModelProviderFeatureSchemaVersionTests()
    {
        _mlContext = new MLContext(seed: 42);
        _mlContext.ComponentCatalog.RegisterAssembly(typeof(SatisfactionPipeline).Assembly);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, false, false)]
    public async Task GetModelAsync_ValidatesCanonicalSlaRiskContract(
        bool mismatchFeatureSchemaVersion,
        bool mismatchContractHash,
        bool mismatchFeatureNames)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        var modelDir = Path.Combine(tempDir, "slarisk");
        Directory.CreateDirectory(modelDir);

        try
        {
            var modelFileName = "model.zip";
            var modelPath = Path.Combine(modelDir, modelFileName);
            var metadataPath = Path.Combine(modelDir, "metadata.json");

            var sampleData = new[]
            {
                new SlaRiskData
                {
                    CategorieId = 1,
                    Priorite = 1,
                    CompanyId = 1,
                    InterventionId = 0,
                    DateCreation = DateTime.UtcNow,
                    SlaDepasse = true,
                    SecteurEntreprise = "IT"
                }
            };

            var dataView = _mlContext.Data.LoadFromEnumerable(sampleData);
            var estimator = _mlContext.Transforms.Concatenate(
                "Features",
                nameof(SlaRiskData.CategorieId),
                nameof(SlaRiskData.Priorite));
            var model = estimator.Fit(dataView);

            await using (var stream = File.Create(modelPath))
            {
                _mlContext.Model.Save(model, dataView.Schema, stream);
            }

            var expectedVersion = FeatureSchemaVersioning.GetVersion(typeof(SlaRiskData));
            var metadata = new ModelMetadata
            {
                Name = "SlaRisk",
                Algorithm = "TestAlgo",
                IsLoaded = false,
                TrainedOn = DateTime.UtcNow,
                TrainingSamples = 1,
                ModelPath = modelPath,
                FileSizeBytes = new FileInfo(modelPath).Length,
                FileHashSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(modelPath))),
                Version = 1,
                FeatureSchemaVersion = expectedVersion,
                ModelInputContractHash = FeatureSchemaVersioning.GetHash(typeof(SlaRiskData)),
                FeatureNames = SlaRiskPipeline.FinalFeatureNames,
                FeatureCount = SlaRiskPipeline.FinalFeatureNames.Length,
                DecisionThreshold = 0.5d
            };

            await MetadataGenerator.GenerateAndPersistMetadataAsync(metadata, metadataPath);
            if (mismatchFeatureSchemaVersion || mismatchContractHash || mismatchFeatureNames)
            {
                var metadataNode = JsonNode.Parse(await File.ReadAllTextAsync(metadataPath))!.AsObject();
                if (mismatchFeatureSchemaVersion)
                {
                    metadataNode["FeatureSchemaVersion"] = expectedVersion + 1;
                }
                if (mismatchContractHash)
                {
                    metadataNode["ModelInputContractHash"] = "INVALID_CONTRACT_HASH";
                }
                if (mismatchFeatureNames)
                {
                    metadataNode["FeatureNames"] = JsonSerializer.SerializeToNode(SlaRiskPipeline.FinalFeatureNames.Reverse());
                }

                metadataNode["MetadataSHA256"] = null;
                var tamperedJson = metadataNode.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
                metadataNode["MetadataSHA256"] = MetadataGenerator.ComputeCanonicalMetadataHashFromJson(tamperedJson);
                await File.WriteAllTextAsync(metadataPath, metadataNode.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            }

            var options = Options.Create(new MlOptions
            {
                ModelsBasePath = tempDir,
                SlaRisk = { ModelFileName = modelFileName }
            });

            var provider = new ModelProvider(_mlContext, options, NullLogger<ModelProvider>.Instance);

            if (mismatchFeatureSchemaVersion || mismatchContractHash || mismatchFeatureNames)
            {
                await Assert.ThrowsAsync<MlFeatureSchemaMismatchException>(() => provider.GetModelAsync("SlaRisk"));
            }
            else
            {
                var loaded = await provider.GetModelAsync("SlaRisk");
                Assert.NotNull(loaded);
                Assert.Equal(
                    FeatureSchemaVersioning.GetHash(typeof(SlaRiskData)),
                    provider.GetMetadata("SlaRisk")!.ModelInputContractHash);
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public async Task GetMetadata_WhenMetadataFileExists_LoadsMetadataFromDisk()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        var modelDir = Path.Combine(tempDir, "satisfaction");
        Directory.CreateDirectory(modelDir);

        try
        {
            var modelFileName = "model.zip";
            var modelPath = Path.Combine(modelDir, modelFileName);
            var metadataPath = Path.Combine(modelDir, "metadata.json");

            var rows = Enumerable.Range(1, 32)
                .Select(index => new SatisfactionData
                {
                    TicketId = index,
                    DateCreation = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(index),
                    CategorieId = 1,
                    Priorite = index % 3,
                    CompanyId = 1,
                    InterventionId = 1,
                    AgentVelocity = 1f,
                    AgentOpenTickets = 1f,
                    AgentAvgResolutionMin = 10f,
                    AgentRating = 4f,
                    AgentTypeEncoded = "synthetic",
                    NbCollaborateurs = 1f,
                    CoutEstime = 5f,
                    CoutEstimeParMinute = 1f,
                    DureeEstimeeMinutes = index * 10f,
                    PrixForfaitaire = 5f,
                    SecteurEntreprise = "IT",
                    ClientNombreTicketsPrecedents = 1f,
                    ClientHistoriqueNoteMoyenne = 3f,
                    ClientHistoriqueDisponible = 1f,
                    AgentNombreTicketsPrecedents = 1f,
                    AgentHistoriqueNoteMoyenne = 3f,
                    AgentHistoriqueDisponible = 1f,
                    CategorieNombreTicketsPrecedents = 1f,
                    CategorieHistoriqueNoteMoyenne = 3f,
                    CategorieHistoriqueDisponible = 1f,
                    SampleWeight = 1f,
                    Note = index % 5 + 1
                })
                .ToArray();
            var dataView = _mlContext.Data.LoadFromEnumerable(rows);
            var satisfactionOptions = new MlOptions();
            satisfactionOptions.Satisfaction.Hyperparameters["numberOfTrees"] = 8;
            satisfactionOptions.Satisfaction.Hyperparameters["numberOfLeaves"] = 4;
            satisfactionOptions.Satisfaction.Hyperparameters["minimumExampleCountPerLeaf"] = 1;
            var model = new SatisfactionPipeline(Options.Create(satisfactionOptions))
                .BuildPipeline(_mlContext)
                .Fit(dataView);
            await using (var stream = File.Create(modelPath))
                _mlContext.Model.Save(model, dataView.Schema, stream);

            var metrics = new RegressionMetricsReport
            {
                MeanAbsoluteError = 0.45,
                RootMeanSquaredError = 0.60,
                RSquared = 0.82
            };

            var metadata = new ModelMetadata
            {
                Name = "Satisfaction",
                Algorithm = "FastForest Regression",
                IsLoaded = false,
                TrainedOn = DateTime.UtcNow,
                TrainingSamples = 10,
                ModelPath = modelPath,
                FileSizeBytes = new FileInfo(modelPath).Length,
                FileHashSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(modelPath))),
                Version = 1,
                FeatureSchemaVersion = FeatureSchemaVersioning.GetVersion(typeof(SatisfactionData)),
                ModelInputContractHash = FeatureSchemaVersioning.GetHash(typeof(SatisfactionData)),
                FeatureNames = SatisfactionPipeline.FinalFeatureNames,
                FeatureCount = SatisfactionPipeline.FinalFeatureNames.Length,
                Report = new TrainingReport
                {
                    RegressionMetrics = metrics
                }
            };

            await MetadataGenerator.GenerateAndPersistMetadataAsync(metadata, metadataPath);

            var options = Options.Create(new MlOptions
            {
                ModelsBasePath = tempDir,
                Satisfaction = { ModelFileName = modelFileName }
            });

            var provider = new ModelProvider(_mlContext, options, NullLogger<ModelProvider>.Instance);

            var loadedMetadata = provider.GetMetadata("Satisfaction");

            Assert.NotNull(loadedMetadata);
            Assert.Equal("Satisfaction", loadedMetadata!.Name);
            Assert.True(loadedMetadata.IsLoaded);
            Assert.Equal(SatisfactionPipeline.FinalFeatureNames, loadedMetadata.FeatureNames);
            Assert.Equal(SatisfactionPipeline.FinalFeatureNames.Length, loadedMetadata.FeatureCount);
            Assert.Equal(
                FeatureSchemaVersioning.GetVersion(typeof(SatisfactionData)),
                loadedMetadata.FeatureSchemaVersion);
            Assert.Equal(
                FeatureSchemaVersioning.GetHash(typeof(SatisfactionData)),
                loadedMetadata.ModelInputContractHash);
            Assert.Equal(metrics, loadedMetadata.Report!.RegressionMetrics);
            Assert.Null(loadedMetadata.Report.BinaryMetrics);
            Assert.Equal(
                Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(modelPath))),
                loadedMetadata.FileHashSha256);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public async Task ReloadModelAsync_WhenPublishedArtifactIsMissing_PropagatesFailure()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(tempDir);

        try
        {
            var options = Options.Create(new MlOptions { ModelsBasePath = tempDir });
            var provider = new ModelProvider(_mlContext, options, NullLogger<ModelProvider>.Instance);

            await Assert.ThrowsAsync<FileNotFoundException>(
                () => provider.ReloadModelAsync("Satisfaction"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void CurrentPipelineFeatureNames_IncludeLiveFeatureBuilderFields()
    {
        var satisfactionFeatureNames = SmartTickets.ML.Training.Pipelines.SatisfactionPipeline.GetFeatureNames();
        var slaRiskFeatureNames = SmartTickets.ML.Training.Pipelines.SlaRiskPipeline.GetFeatureNames();

        Assert.Contains("AgentTypeEncoded", satisfactionFeatureNames);
        Assert.Contains("SecteurEntreprise", satisfactionFeatureNames);
        Assert.Equal(24, satisfactionFeatureNames.Count);

        Assert.Contains(nameof(SlaRiskData.AgeMinutes), slaRiskFeatureNames);
        Assert.Contains(nameof(SlaRiskData.ElapsedSlaRatio), slaRiskFeatureNames);
        Assert.Contains(nameof(SlaRiskData.RemainingSlaMinutes), slaRiskFeatureNames);
        Assert.DoesNotContain("CollaborateursTempsPasseMoyen", slaRiskFeatureNames);
        Assert.Equal(23, slaRiskFeatureNames.Count);
    }

    [Fact]
    public void SlaRiskModelInputContractHashAndVersionAreStableAndDescriptorBased()
    {
        var descriptors = SlaRiskPipeline.GetModelInputContractDescriptors();

        Assert.Equal(23, SlaRiskPipeline.FinalFeatureNames.Length);
        Assert.Equal(
            FeatureSchemaVersioning.GetHash(typeof(SlaRiskData)),
            FeatureSchemaVersioning.GetHash(descriptors));
        Assert.Equal(
            FeatureSchemaVersioning.GetVersion(typeof(SlaRiskData)),
            FeatureSchemaVersioning.GetVersion(descriptors));

        var priorityDescriptor = descriptors.Single(value => value.StartsWith("feature=Priorite|", StringComparison.Ordinal));
        var priorityPosition = Array.IndexOf(descriptors.ToArray(), priorityDescriptor);
        Assert.NotEqual(
            FeatureSchemaVersioning.GetHash(descriptors),
            FeatureSchemaVersioning.GetHash(descriptors.Reverse()));
        Assert.NotEqual(
            FeatureSchemaVersioning.GetHash(descriptors),
            FeatureSchemaVersioning.GetHash(descriptors.Select(value => value == priorityDescriptor
                ? value.Replace("outputType=System.Single", "outputType=System.Double", StringComparison.Ordinal)
                : value)));
        Assert.NotEqual(
            FeatureSchemaVersioning.GetHash(descriptors),
            FeatureSchemaVersioning.GetHash(descriptors.Select(value => value == priorityDescriptor
                ? value.Replace("source=Priorite", "source=Other", StringComparison.Ordinal)
                : value)));
        Assert.NotEqual(
            FeatureSchemaVersioning.GetHash(descriptors),
            FeatureSchemaVersioning.GetHash(descriptors.Select(value => value == priorityDescriptor
                ? value.Replace("transform=Identity", "transform=Standardize", StringComparison.Ordinal)
                : value)));
        var reorderedDescriptors = descriptors.ToArray();
        reorderedDescriptors[priorityPosition] = priorityDescriptor.Replace("|order=1", "|order=9", StringComparison.Ordinal);
        Assert.NotEqual(FeatureSchemaVersioning.GetHash(descriptors), FeatureSchemaVersioning.GetHash(reorderedDescriptors));

        Assert.DoesNotContain(descriptors, descriptor =>
            descriptor.Contains(nameof(SlaRiskData.AsOf), StringComparison.Ordinal)
            || descriptor.Contains(nameof(SlaRiskData.LandmarkPct), StringComparison.Ordinal)
            || descriptor.Contains(nameof(SlaRiskData.DatasetSplit), StringComparison.Ordinal)
            || descriptor.Contains(nameof(SlaRiskData.ObservationType), StringComparison.Ordinal));
        Assert.Contains(descriptors, descriptor => descriptor.Contains("transform=MapValueToKey>OneHotEncoding:Indicator", StringComparison.Ordinal));
        Assert.Contains(descriptors, descriptor => descriptor.Contains("|role=Numeric", StringComparison.Ordinal));
    }

    [CanonicalModelArtifactFact]
    public async Task ModelProvider_LoadsTheCurrentCanonicalArtifactThroughCanonicalContract()
    {
        var repoRoot = FindRepositoryRoot();
        var options = Options.Create(new MlOptions
        {
            ModelsBasePath = Path.Combine(repoRoot, "Models"),
            SlaRisk = { ModelFileName = "model.zip" }
        });
        var provider = new ModelProvider(
            _mlContext,
            options,
            NullLogger<ModelProvider>.Instance);

        var model = await provider.GetModelAsync("SlaRisk");
        var currentStateSchema = _mlContext.Data
            .LoadFromEnumerable(Array.Empty<SlaRiskData>())
            .Schema;
        var outputSchema = model.GetOutputSchema(currentStateSchema);

        Assert.NotNull(model);
        Assert.True(outputSchema.Count > 0);
        Assert.Equal(
            "25928ACE46CC02F0E226566E5616AA8A84C3DC2AD19813BB49B77364B118BC67",
            provider.GetMetadata("SlaRisk")!.FileHashSha256);
        Assert.Equal(
            FeatureSchemaVersioning.GetVersion(typeof(SlaRiskData)),
            provider.GetMetadata("SlaRisk")!.FeatureSchemaVersion);
        Assert.Equal(
            SlaRiskPipeline.FinalFeatureNames,
            provider.GetMetadata("SlaRisk")!.FeatureNames);
    }

    [CanonicalModelArtifactFact]
    public void CurrentModelArtifactLocator_ResolvesCanonicalPathsOnly()
    {
        var repoRoot = FindRepositoryRoot();

        var satisfactionArtifact = CurrentModelArtifactLocator.ResolveArtifactPath(repoRoot, "Satisfaction");
        var satisfactionMetadata = CurrentModelArtifactLocator.ResolveMetadataPath(repoRoot, "Satisfaction");
        var slaRiskArtifact = CurrentModelArtifactLocator.ResolveArtifactPath(repoRoot, "SlaRisk");
        var slaRiskMetadata = CurrentModelArtifactLocator.ResolveMetadataPath(repoRoot, "SlaRisk");

        Assert.True(File.Exists(satisfactionArtifact), $"Missing current Satisfaction artifact: {satisfactionArtifact}");
        Assert.True(File.Exists(satisfactionMetadata), $"Missing current Satisfaction metadata: {satisfactionMetadata}");
        Assert.Contains("Models\\satisfaction", satisfactionArtifact, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Models\\satisfaction", satisfactionMetadata, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Models\\Challengers", satisfactionArtifact, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SmartTickets.Api\\Models", satisfactionArtifact, StringComparison.OrdinalIgnoreCase);

        Assert.True(File.Exists(slaRiskArtifact), $"Missing current SlaRisk artifact: {slaRiskArtifact}");
        Assert.True(File.Exists(slaRiskMetadata), $"Missing current SlaRisk metadata: {slaRiskMetadata}");
        Assert.Contains("Models\\slarisk", slaRiskArtifact, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Models\\slarisk", slaRiskMetadata, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Models\\Challengers", slaRiskArtifact, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SmartTickets.Api\\Models", slaRiskArtifact, StringComparison.OrdinalIgnoreCase);
    }
}
