using System.Collections;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.ML;
using SmartTickets.ML.Caching;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Data.Models;
using SmartTickets.ML.Exceptions;
using SmartTickets.ML.Predictions;
using SmartTickets.ML.Provenance;
using SmartTickets.ML.Training.Pipelines;
using SmartTickets.ML.Training.Trainers;
using SmartTickets.ML.Utilities;
using Xunit;

namespace SmartTickets.Tests.ML;

public sealed class CanonicalModelArtifactContractTests
{
    [Fact]
    public async Task MetadataGeneratorEmitsTheCanonicalSatisfactionContract()
    {
        var metadataPath = Path.Combine(
            Path.GetTempPath(),
            $"satisfaction-contract-{Guid.NewGuid():N}.json");
        try
        {
            await MetadataGenerator.GenerateAndPersistMetadataAsync(
                new ModelMetadata { Name = "Satisfaction" },
                metadataPath);
            using var metadata = JsonDocument.Parse(await File.ReadAllTextAsync(metadataPath));
            var root = metadata.RootElement;

            Assert.Equal(
                FeatureSchemaVersioning.GetVersion(typeof(SatisfactionData)),
                root.GetProperty("FeatureSchemaVersion").GetInt32());
            Assert.Equal(
                FeatureSchemaVersioning.GetHash(typeof(SatisfactionData)),
                root.GetProperty("ModelInputContractHash").GetString());
            Assert.Equal(
                SatisfactionPipeline.FinalFeatureNames.Length,
                root.GetProperty("FeatureCount").GetInt32());
            Assert.Equal(
                SatisfactionPipeline.FinalFeatureNames,
                root.GetProperty("FeatureNames").EnumerateArray().Select(feature => feature.GetString()));
            Assert.Equal(
                root.GetProperty("MetadataSHA256").GetString(),
                MetadataGenerator.ComputeCanonicalMetadataHashFromJson(await File.ReadAllTextAsync(metadataPath)));
        }
        finally
        {
            if (File.Exists(metadataPath))
            {
                File.Delete(metadataPath);
            }
        }
    }

    [Fact]
    public void CanonicalSlaRiskTrainerAcceptsTheOofPathAndRejectsIncompletePipelines()
    {
        var guard = typeof(TrainerService)
            .GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
            .Single(method => method.Name == "EnsureCanonicalPublicationContract"
                && method.GetParameters().Length == 1);
        var canonicalPipeline = new SlaRiskPipeline(Options.Create(new MlOptions()));

        guard.Invoke(null, [canonicalPipeline]);

        var exception = Assert.Throws<TargetInvocationException>(() =>
            guard.Invoke(null, [new IncompleteSlaRiskPipeline()]));

        Assert.IsType<MlTrainingException>(exception.InnerException);
        guard.Invoke(null, [new SatisfactionPipeline(Options.Create(new MlOptions()))]);

        var publicationGuard = typeof(TrainerService)
            .GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
            .Single(method => method.Name == "EnsureCanonicalPublicationContract"
                && method.GetParameters().Length == 3);
        var publicationException = Assert.Throws<TargetInvocationException>(() =>
            publicationGuard.Invoke(null, [canonicalPipeline, null, null]));
        Assert.IsType<MlTrainingException>(publicationException.InnerException);
    }

    [CanonicalModelArtifactFact]
    public void PublicationGuardAcceptsCanonicalArtifactWithGroupedOofEvidence()
    {
        var repoRoot = Environment.GetEnvironmentVariable("SMARTTICKETS_REPO_ROOT");
        if (string.IsNullOrWhiteSpace(repoRoot))
        {
            repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        }

        var modelPath = Path.Combine(repoRoot, "Models", "SlaRisk", "model.zip");
        using var stream = File.OpenRead(modelPath);
        var model = new MLContext(seed: 42).Model.Load(stream, out _);
        var calibrator = FindModelComponent(
            model,
            "Microsoft.ML.Calibrators.PlattCalibratorTransformer");
        Assert.NotNull(calibrator);

        var predictionType = typeof(TrainerService).GetNestedType(
            "SlaRiskOofPrediction",
            BindingFlags.NonPublic)!;
        var predictionConstructor = predictionType.GetConstructors(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Single(constructor => constructor.GetParameters().Length == 7);
        var predictions = (IList)Activator.CreateInstance(
            typeof(List<>).MakeGenericType(predictionType))!;
        for (var fold = 0; fold < 5; fold++)
        {
            predictions.Add(predictionConstructor.Invoke(
            [
                fold + 1,
                fold % 2 == 0,
                fold / 10f,
                fold % 2 == 0,
                1f,
                fold,
                fold / 10f
            ]));
        }

        var evidenceType = typeof(TrainerService).GetNestedType(
            "SlaRiskOofCalibrationEvidence",
            BindingFlags.NonPublic)!;
        var evidenceConstructor = evidenceType.GetConstructors(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Single(constructor => constructor.GetParameters().Length == 5);
        var evidence = evidenceConstructor.Invoke(
        [
            5,
            Enumerable.Range(1, 5).ToDictionary(ticketId => ticketId, ticketId => ticketId - 1),
            predictions,
            calibrator,
            42
        ]);
        var publicationGuard = typeof(TrainerService)
            .GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
            .Single(method => method.Name == "EnsureCanonicalPublicationContract"
                && method.GetParameters().Length == 3);

        publicationGuard.Invoke(
            null,
            [new SlaRiskPipeline(Options.Create(new MlOptions())), model, evidence]);
    }

    [Fact]
    public void SlaRiskOofAssignmentsKeepEveryTicketGroupTogetherDeterministically()
    {
        var observations = Enumerable.Range(1, 20)
            .SelectMany(ticketId => Enumerable.Range(0, 3)
                .Select(landmark => new SlaRiskData
                {
                    TicketId = ticketId,
                    SlaDepasse = ticketId % 4 == 0,
                    SampleWeight = 1f / 3f,
                    LandmarkPct = landmark / 3f
                }))
            .ToArray();
        var assign = typeof(TrainerService).GetMethod(
            "AssignSlaRiskOofFolds",
            BindingFlags.Static | BindingFlags.NonPublic)!;

        var first = (IReadOnlyDictionary<int, int>)assign.Invoke(null, [observations, 5, 42])!;
        var repeated = (IReadOnlyDictionary<int, int>)assign.Invoke(null, [observations.Reverse().ToArray(), 5, 42])!;

        Assert.Equal(first.OrderBy(pair => pair.Key), repeated.OrderBy(pair => pair.Key));
        Assert.Equal(20, first.Count);
        Assert.Equal(5, first.Values.Distinct().Count());
        Assert.All(observations, row => Assert.Contains(row.TicketId, first.Keys));
    }

    [CanonicalModelArtifactTheory]
    [InlineData(
        "SlaRisk",
        "25928ACE46CC02F0E226566E5616AA8A84C3DC2AD19813BB49B77364B118BC67",
        23)]
    [InlineData(
        "Satisfaction",
        "76DEC1168F5DF4A963CA0EF10585EC1256D26E97A762B0EF48BB3DB77F8A0781",
        24)]
    public async Task CanonicalArtifact_LoadsWithCurrentInputContract(
        string modelName,
        string expectedArtifactHash,
        int expectedFeatureCount)
    {
        var repoRoot = Environment.GetEnvironmentVariable("SMARTTICKETS_REPO_ROOT");
        if (string.IsNullOrWhiteSpace(repoRoot))
        {
            repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        }

        var modelPath = Path.Combine(repoRoot, "Models", modelName, "model.zip");
        var metadataPath = Path.Combine(repoRoot, "Models", modelName, "metadata.json");
        var actualHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(modelPath)));
        var buildConfiguration = new DirectoryInfo(
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."))).Name;

        Assert.Equal(expectedArtifactHash, actualHash);
        var runtimeCopyPath = Path.Combine(
            repoRoot,
            "SmartTickets.Api",
            "bin",
            buildConfiguration,
            "net8.0",
            "Models",
            modelName,
            "model.zip");
        Assert.True(File.Exists(runtimeCopyPath), $"Runtime artifact copy was not found at '{runtimeCopyPath}'.");
        Assert.Equal(
            expectedArtifactHash,
            Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(runtimeCopyPath))));

        using var metadata = JsonDocument.Parse(File.ReadAllText(metadataPath));
        var metadataRoot = metadata.RootElement;
        var expectedFeatures = modelName == "SlaRisk"
            ? SlaRiskPipeline.FinalFeatureNames
            : SatisfactionPipeline.FinalFeatureNames;
        Assert.Equal(expectedFeatureCount, expectedFeatures.Length);
        Assert.Equal(expectedFeatureCount, metadataRoot.GetProperty("FeatureNames").GetArrayLength());
        Assert.Equal(
            expectedFeatures,
            metadataRoot.GetProperty("FeatureNames")
                .EnumerateArray()
                .Select(feature => feature.GetString())
                .ToArray());
        Assert.Equal(
            expectedFeatures.Length,
            metadataRoot.GetProperty("FeatureCount").GetInt32());
        Assert.Equal(
            FeatureSchemaVersioning.GetVersion(
                modelName == "SlaRisk" ? typeof(SlaRiskData) : typeof(SatisfactionData)),
            metadataRoot.GetProperty("FeatureSchemaVersion").GetInt32());
        Assert.Equal(
            FeatureSchemaVersioning.GetHash(
                modelName == "SlaRisk" ? typeof(SlaRiskData) : typeof(SatisfactionData)),
            metadataRoot.GetProperty("ModelInputContractHash").GetString());
        Assert.Equal(
            metadataRoot.GetProperty("MetadataSHA256").GetString(),
            MetadataGenerator.ComputeCanonicalMetadataHashFromJson(File.ReadAllText(metadataPath)));
        if (modelName == "Satisfaction")
        {
            var uncontractedMetadata = JsonSerializer.Deserialize<ModelMetadata>(
                File.ReadAllText(metadataPath))! with
            {
                ModelInputContractHash = null
            };
            var schemaValidator = typeof(ModelProvider).GetMethod(
                "ValidateFeatureSchemaVersion",
                BindingFlags.Static | BindingFlags.NonPublic)!;
            var exception = Assert.Throws<System.Reflection.TargetInvocationException>(() =>
                schemaValidator.Invoke(
                    null,
                    [modelName, uncontractedMetadata, modelPath, expectedArtifactHash]));
            Assert.IsType<SmartTickets.ML.Exceptions.MlFeatureSchemaMismatchException>(exception.InnerException);
        }
        Assert.Equal(
            modelName == "SlaRisk"
                ? "FastForest Binary Classification + PlattCalibrator"
                : "FastForest Regression",
            metadataRoot.GetProperty("Algorithm").GetString());
        Assert.Equal(
            modelName == "SlaRisk"
                ? "FastForest Binary Classification + PlattCalibrator"
                : "FastForest Regression",
            (modelName == "SlaRisk"
                ? (ITrainingPipeline)new SlaRiskPipeline(Options.Create(new MlOptions()))
                : new SatisfactionPipeline(Options.Create(new MlOptions()))).AlgorithmName);
        if (modelName == "SlaRisk")
        {
            Assert.Equal("PERSISTED_OOF", metadataRoot.GetProperty("ThresholdCalibrationDataset").GetString());
            Assert.NotEqual("NOT_AVAILABLE", metadataRoot.GetProperty("ThresholdCalibrationProtocol").GetString());
            var trainingConfiguration = metadataRoot.GetProperty("TrainingConfiguration");
            Assert.Equal("PlattCalibrator", trainingConfiguration.GetProperty("calibration").GetString());
            Assert.Equal(5, trainingConfiguration.GetProperty("oofFoldCount").GetInt32());
            Assert.Equal("TicketId", trainingConfiguration.GetProperty("oofGrouping").GetString());
        }

        using var stream = File.OpenRead(modelPath);
        var mlContext = new MLContext(seed: 42);
        var model = mlContext.Model.Load(stream, out var storedInputSchema);
        var currentInputSchema = modelName == "SlaRisk"
            ? mlContext.Data.LoadFromEnumerable(Array.Empty<SlaRiskData>()).Schema
            : mlContext.Data.LoadFromEnumerable(Array.Empty<SatisfactionData>()).Schema;

        var currentScoringSchema = model.GetOutputSchema(currentInputSchema);
        Assert.NotEmpty(currentScoringSchema);
        Assert.Equal(
            currentInputSchema.Select(column => column.Name),
            storedInputSchema.Select(column => column.Name));
        var sourcePipeline = modelName == "SlaRisk"
            ? (ITrainingPipeline)new SlaRiskPipeline(Options.Create(new MlOptions()))
            : new SatisfactionPipeline(Options.Create(new MlOptions()));
        var sourcePipelineTypes = GetModelComponentTypes(sourcePipeline.BuildPipeline(mlContext));
        Assert.Contains(sourcePipelineTypes, name => name.Contains("FastForest", StringComparison.OrdinalIgnoreCase));

        var componentTypes = GetModelComponentTypes(model);
        Assert.NotEmpty(componentTypes);
        Assert.Contains(componentTypes, name => name.Contains(
            modelName == "SlaRisk"
                ? "FastForestBinaryModelParameters"
                : "FastForestRegressionModelParameters",
            StringComparison.Ordinal));
        Assert.DoesNotContain(componentTypes, name => name.Contains("LightGbm", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(componentTypes, name => name.Contains("FastTreeBinaryModelParameters", StringComparison.Ordinal));

        if (modelName == "SlaRisk")
        {
            Assert.Contains(componentTypes, name => name.Contains("PlattCalibratorTransformer", StringComparison.Ordinal));
            Assert.Contains(currentScoringSchema, column => column.Name == "Probability");
            Assert.Contains(currentScoringSchema, column => column.Name == "PredictedLabel");
            using var predictionEngine = mlContext.Model.CreatePredictionEngine<SlaRiskData, SlaRiskPrediction>(model);
            var prediction = predictionEngine.Predict(new SlaRiskData
            {
                CategorieId = 999f,
                CompanyId = 999_999f,
                InterventionId = 999_999f,
                AgentType = "UNKNOWN",
                SecteurEntreprise = "UNKNOWN"
            });
            Assert.InRange(prediction.ProbabiliteDepassement, 0f, 1f);
        }
        else
        {
            Assert.DoesNotContain(componentTypes, name => name.Contains("Calibrator", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(currentScoringSchema, column => column.Name == "Score");
            using var predictionEngine = mlContext.Model.CreatePredictionEngine<SatisfactionData, SatisfactionPrediction>(model);
            var prediction = predictionEngine.Predict(new SatisfactionData
            {
                CategorieId = 999f,
                CompanyId = 999_999f,
                InterventionId = 999_999f,
                AgentTypeEncoded = "UNKNOWN",
                SecteurEntreprise = "UNKNOWN"
            });
            Assert.True(float.IsFinite(prediction.NotePredite));
        }

        var options = Options.Create(new MlOptions
        {
            ModelsBasePath = Path.Combine(repoRoot, "Models")
        });
        var runtimeProvider = new ModelProvider(
            new MLContext(seed: 42),
            options,
            NullLogger<ModelProvider>.Instance);
        var runtimeModel = await runtimeProvider.GetModelAsync(modelName);
        Assert.NotNull(runtimeModel);
    }

    private static IReadOnlyList<string> GetModelComponentTypes(object root)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var componentTypes = new HashSet<string>(StringComparer.Ordinal);
        Visit(root, visited, componentTypes, depth: 0);
        return componentTypes.OrderBy(name => name, StringComparer.Ordinal).ToArray();
    }

    private static object? FindModelComponent(object root, string fullTypeName)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<object>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (!visited.Add(current))
            {
                continue;
            }

            if (string.Equals(current.GetType().FullName, fullTypeName, StringComparison.Ordinal))
            {
                return current;
            }

            if (current is IEnumerable sequence)
            {
                foreach (var item in sequence)
                {
                    if (item is not null)
                    {
                        pending.Push(item);
                    }
                }
            }

            for (var type = current.GetType(); type is not null; type = type.BaseType)
            {
                foreach (var field in type.GetFields(
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (field.GetValue(current) is { } value
                        && !value.GetType().IsPrimitive
                        && value is not string)
                    {
                        pending.Push(value);
                    }
                }
            }
        }

        return null;
    }

    private sealed class IncompleteSlaRiskPipeline : ITrainingPipeline
    {
        public string ModelName => "SlaRisk";
        public MlTaskType TaskType => MlTaskType.BinaryClassification;
        public string AlgorithmName => "FastForest Binary Classification";
        public string LabelColumnName => "Label";
        public string FeatureColumnName => "Features";
        public Type InputType => typeof(SlaRiskData);
        public string ModelFileName => "model.zip";
        public string? ChronologicalSortColumnName => nameof(SlaRiskData.DateCreation);

        public IEstimator<ITransformer> BuildPipeline(MLContext mlContext)
            => throw new NotSupportedException("This fixture represents a non-canonical incomplete path.");
    }

    private static void Visit(object? value, HashSet<object> visited, HashSet<string> componentTypes, int depth)
    {
        if (value is null || depth > 8 || value is string || value.GetType().IsPrimitive)
        {
            return;
        }

        if (value is IEnumerable sequence)
        {
            foreach (var item in sequence)
            {
                Visit(item, visited, componentTypes, depth + 1);
            }

            return;
        }

        var type = value.GetType();
        if (!visited.Add(value) || !type.Assembly.GetName().Name!.StartsWith("Microsoft.ML", StringComparison.Ordinal))
        {
            return;
        }

        if (type.FullName is { } typeName
            && (typeName.Contains("FastTree", StringComparison.OrdinalIgnoreCase)
                || typeName.Contains("FastForest", StringComparison.OrdinalIgnoreCase)
                || typeName.Contains("LightGbm", StringComparison.OrdinalIgnoreCase)
                || typeName.Contains("Calibrator", StringComparison.OrdinalIgnoreCase)
                || typeName.Contains("Transformer", StringComparison.OrdinalIgnoreCase)))
        {
            componentTypes.Add(typeName);
        }

        for (var currentType = type; currentType is not null; currentType = currentType.BaseType)
        {
            foreach (var field in currentType.GetFields(
                         BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                Visit(field.GetValue(value), visited, componentTypes, depth + 1);
            }
        }
    }
}
