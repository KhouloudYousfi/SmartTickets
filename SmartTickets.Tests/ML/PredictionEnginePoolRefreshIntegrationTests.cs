using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.ML;
using Microsoft.Extensions.Options;
using Microsoft.ML;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Data.Models;
using SmartTickets.ML.Caching;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Predictions;
using SmartTickets.ML.Provenance;
using SmartTickets.ML.Training;
using SmartTickets.ML.Training.Pipelines;
using SmartTickets.ML.Utilities;
using Xunit.Sdk;

namespace SmartTickets.Tests.ML;

public sealed class PredictionEnginePoolRefreshIntegrationTests
{
    private static readonly TimeSpan RefreshTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);

    [Fact]
    public async Task SlaRiskRuntime_ExplicitlyActivatesPublishedModel_WhenWatcherDoesNotRefreshPool()
    {
        using var temporaryRoot = TemporaryModelRoot.Create();
        var mlContext = CreateMlContext();
        var options = CreateTestOptions();
        var rows = CreateSlaRiskRows(invertLabel: false);
        var dataView = mlContext.Data.LoadFromEnumerable(rows);
        var pipeline = new SlaRiskPipeline(Options.Create(options));
        var firstModel = pipeline.BuildPipeline(mlContext).Fit(dataView);
        var secondRows = CreateSlaRiskRows(invertLabel: true);
        var secondDataView = mlContext.Data.LoadFromEnumerable(secondRows);
        var secondModel = pipeline.BuildPipeline(mlContext).Fit(secondDataView);
        var sourceDirectory = Path.Combine(temporaryRoot.Path, "source", "SlaRisk");
        var firstSourcePath = SaveModel(mlContext, firstModel, dataView.Schema, sourceDirectory, "first.zip");
        var secondSourcePath = SaveModel(mlContext, secondModel, secondDataView.Schema, sourceDirectory, "second.zip");
        var firstLoaded = mlContext.Model.Load(firstSourcePath, out _);
        var secondLoaded = mlContext.Model.Load(secondSourcePath, out _);
        using var firstEngine = mlContext.Model.CreatePredictionEngine<SlaRiskData, SlaRiskPrediction>(firstLoaded);
        using var secondEngine = mlContext.Model.CreatePredictionEngine<SlaRiskData, SlaRiskPrediction>(secondLoaded);
        var differingProbe = rows
            .Select(row => new
            {
                Input = row,
                First = firstEngine.Predict(row),
                Second = secondEngine.Predict(row)
            })
            .FirstOrDefault(result => !SamePrediction(result.First, result.Second));
        var probe = differingProbe
            ?? throw new XunitException("The deterministic synthetic SLA models did not produce distinguishable outputs.");

        var targetDirectory = Path.Combine(temporaryRoot.Path, "Models", "SlaRisk");
        Directory.CreateDirectory(Path.GetDirectoryName(targetDirectory)!);
        var publisher = CreatePublisher();
        var firstStagedDirectory = await PreparePublicationAsync(
            temporaryRoot.Path,
            "SlaRisk",
            firstSourcePath,
            targetDirectory,
            version: 1,
            trainingSamples: rows.Length,
            SlaRiskPipeline.FinalFeatureNames,
            typeof(SlaRiskData));
        publisher.Publish(firstStagedDirectory, targetDirectory);
        await VerifyPublishedMetadataAsync<SlaRiskData>(
            Path.Combine(targetDirectory, "model.zip"),
            Path.Combine(targetDirectory, "metadata.json"),
            "SlaRisk");

        var modelPath = Path.Combine(targetDirectory, "model.zip");
        var runtime = new ModelProvider(
            mlContext,
            Options.Create(new MlOptions { ModelsBasePath = Path.Combine(temporaryRoot.Path, "Models") }),
            NullLogger<ModelProvider>.Instance);
        using var firstCandidate = await runtime.PrepareCandidateAsync("SlaRisk", modelPath);
        runtime.ActivateCandidate(firstCandidate);

        using var poolServices = new ServiceCollection()
            .AddLogging()
            .AddPredictionEnginePool<SlaRiskData, SlaRiskPrediction>()
            .FromFile(modelName: "SlaRisk", filePath: modelPath, watchForChanges: true)
            .Services
            .BuildServiceProvider();
        var pool = poolServices.GetRequiredService<PredictionEnginePool<SlaRiskData, SlaRiskPrediction>>();
        var initialPrediction = pool.Predict("SlaRisk", probe.Input);
        Assert.True(SamePrediction(probe.First, initialPrediction),
            $"Initial pool output did not match model 1. Expected {Format(probe.First)}; observed {Format(initialPrediction)}.");

        var secondStagedDirectory = await PreparePublicationAsync(
            temporaryRoot.Path,
            "SlaRisk",
            secondSourcePath,
            targetDirectory,
            version: 2,
            trainingSamples: rows.Length,
            SlaRiskPipeline.FinalFeatureNames,
            typeof(SlaRiskData));
        using var secondCandidate = await runtime.PrepareCandidateAsync(
            "SlaRisk",
            Path.Combine(secondStagedDirectory, "model.zip"));
        publisher.Publish(secondStagedDirectory, targetDirectory);
        await VerifyPublishedMetadataAsync<SlaRiskData>(
            modelPath,
            Path.Combine(targetDirectory, "metadata.json"),
            "SlaRisk");

        var observedPrediction = await ObservePredictionAsync(
            () => pool.Predict("SlaRisk", probe.Input),
            $"SlaRisk model 2 output {Format(probe.Second)}",
            Format);

        Assert.True(SamePrediction(probe.First, observedPrediction),
            $"The watcher unexpectedly changed the prediction. Last output: {Format(observedPrediction)}.");
        Assert.False(SamePrediction(probe.Second, observedPrediction));

        runtime.ActivateCandidate(secondCandidate);

        var explicitPrediction = runtime.Predict<SlaRiskData, SlaRiskPrediction>("SlaRisk", probe.Input);
        Assert.True(SamePrediction(probe.Second, explicitPrediction.Prediction));
        Assert.Equal(2, explicitPrediction.Metadata.Version);
        Assert.Equal(
            await ComputeSha256Async(modelPath),
            explicitPrediction.Metadata.FileHashSha256);
    }

    [Fact]
    public async Task SatisfactionRuntime_ExplicitlyActivatesPublishedModel_WhenWatcherDoesNotRefreshPool()
    {
        using var temporaryRoot = TemporaryModelRoot.Create();
        var mlContext = CreateMlContext();
        var options = CreateTestOptions();
        var firstRows = CreateSatisfactionRows(note: 1.25f);
        var secondRows = CreateSatisfactionRows(note: 4.75f);
        var firstDataView = mlContext.Data.LoadFromEnumerable(firstRows);
        var secondDataView = mlContext.Data.LoadFromEnumerable(secondRows);
        var pipeline = new SatisfactionPipeline(Options.Create(options));
        var firstModel = pipeline.BuildPipeline(mlContext).Fit(firstDataView);
        var secondModel = pipeline.BuildPipeline(mlContext).Fit(secondDataView);
        var sourceDirectory = Path.Combine(temporaryRoot.Path, "source", "Satisfaction");
        var firstSourcePath = SaveModel(mlContext, firstModel, firstDataView.Schema, sourceDirectory, "first.zip");
        var secondSourcePath = SaveModel(mlContext, secondModel, secondDataView.Schema, sourceDirectory, "second.zip");
        var firstLoaded = mlContext.Model.Load(firstSourcePath, out _);
        var secondLoaded = mlContext.Model.Load(secondSourcePath, out _);
        using var firstEngine = mlContext.Model.CreatePredictionEngine<SatisfactionData, SatisfactionPrediction>(firstLoaded);
        using var secondEngine = mlContext.Model.CreatePredictionEngine<SatisfactionData, SatisfactionPrediction>(secondLoaded);
        var probe = firstRows[0];
        var firstExpected = firstEngine.Predict(probe);
        var secondExpected = secondEngine.Predict(probe);

        Assert.False(SamePrediction(firstExpected, secondExpected),
            $"Synthetic Satisfaction models did not produce distinguishable outputs: {Format(firstExpected)}.");

        var targetDirectory = Path.Combine(temporaryRoot.Path, "Models", "Satisfaction");
        Directory.CreateDirectory(Path.GetDirectoryName(targetDirectory)!);
        var publisher = CreatePublisher();
        var firstStagedDirectory = await PreparePublicationAsync(
            temporaryRoot.Path,
            "Satisfaction",
            firstSourcePath,
            targetDirectory,
            version: 1,
            trainingSamples: firstRows.Length,
            SatisfactionPipeline.FinalFeatureNames,
            typeof(SatisfactionData));
        publisher.Publish(firstStagedDirectory, targetDirectory);
        await VerifyPublishedMetadataAsync<SatisfactionData>(
            Path.Combine(targetDirectory, "model.zip"),
            Path.Combine(targetDirectory, "metadata.json"),
            "Satisfaction");

        var modelPath = Path.Combine(targetDirectory, "model.zip");
        var runtime = new ModelProvider(
            mlContext,
            Options.Create(new MlOptions { ModelsBasePath = Path.Combine(temporaryRoot.Path, "Models") }),
            NullLogger<ModelProvider>.Instance);
        using var firstCandidate = await runtime.PrepareCandidateAsync("Satisfaction", modelPath);
        runtime.ActivateCandidate(firstCandidate);

        using var poolServices = new ServiceCollection()
            .AddLogging()
            .AddPredictionEnginePool<SatisfactionData, SatisfactionPrediction>()
            .FromFile(modelName: "Satisfaction", filePath: modelPath, watchForChanges: true)
            .Services
            .BuildServiceProvider();
        var pool = poolServices.GetRequiredService<PredictionEnginePool<SatisfactionData, SatisfactionPrediction>>();
        var initialPrediction = pool.Predict("Satisfaction", probe);
        Assert.True(SamePrediction(firstExpected, initialPrediction),
            $"Initial pool output did not match model 1. Expected {Format(firstExpected)}; observed {Format(initialPrediction)}.");

        var secondStagedDirectory = await PreparePublicationAsync(
            temporaryRoot.Path,
            "Satisfaction",
            secondSourcePath,
            targetDirectory,
            version: 2,
            trainingSamples: secondRows.Length,
            SatisfactionPipeline.FinalFeatureNames,
            typeof(SatisfactionData));
        using var secondCandidate = await runtime.PrepareCandidateAsync(
            "Satisfaction",
            Path.Combine(secondStagedDirectory, "model.zip"));
        publisher.Publish(secondStagedDirectory, targetDirectory);
        await VerifyPublishedMetadataAsync<SatisfactionData>(
            modelPath,
            Path.Combine(targetDirectory, "metadata.json"),
            "Satisfaction");

        var observedPrediction = await ObservePredictionAsync(
            () => pool.Predict("Satisfaction", probe),
            $"Satisfaction model 2 output {Format(secondExpected)}",
            Format);

        Assert.True(SamePrediction(firstExpected, observedPrediction),
            $"The watcher unexpectedly changed the prediction. Last output: {Format(observedPrediction)}.");
        Assert.False(SamePrediction(secondExpected, observedPrediction));

        runtime.ActivateCandidate(secondCandidate);

        var explicitPrediction = runtime.Predict<SatisfactionData, SatisfactionPrediction>(
            "Satisfaction",
            probe);
        Assert.True(SamePrediction(secondExpected, explicitPrediction.Prediction));
        Assert.Equal(2, explicitPrediction.Metadata.Version);
        Assert.Equal(
            await ComputeSha256Async(modelPath),
            explicitPrediction.Metadata.FileHashSha256);
    }

    [Fact]
    public async Task Runtime_InitializationLoadsBothCanonicalModelGenerationsFromTemporaryArtifacts()
    {
        using var temporaryRoot = TemporaryModelRoot.Create();
        var mlContext = CreateMlContext();
        var options = CreateTestOptions();
        var modelsRoot = Path.Combine(temporaryRoot.Path, "Models");
        var publisher = CreatePublisher();

        var slaRows = CreateSlaRiskRows(invertLabel: false);
        var slaData = mlContext.Data.LoadFromEnumerable(slaRows);
        var slaModel = new SlaRiskPipeline(Options.Create(options)).BuildPipeline(mlContext).Fit(slaData);
        var slaSource = SaveModel(
            mlContext,
            slaModel,
            slaData.Schema,
            Path.Combine(temporaryRoot.Path, "source", "SlaRisk"),
            "initial.zip");
        var slaTargetDirectory = Path.Combine(modelsRoot, "SlaRisk");
        Directory.CreateDirectory(Path.GetDirectoryName(slaTargetDirectory)!);
        var slaStage = await PreparePublicationAsync(
            temporaryRoot.Path,
            "SlaRisk",
            slaSource,
            slaTargetDirectory,
            version: 1,
            trainingSamples: slaRows.Length,
            SlaRiskPipeline.FinalFeatureNames,
            typeof(SlaRiskData));
        publisher.Publish(slaStage, slaTargetDirectory);

        var satisfactionRows = CreateSatisfactionRows(note: 3.5f);
        var satisfactionData = mlContext.Data.LoadFromEnumerable(satisfactionRows);
        var satisfactionModel = new SatisfactionPipeline(Options.Create(options)).BuildPipeline(mlContext).Fit(satisfactionData);
        var satisfactionSource = SaveModel(
            mlContext,
            satisfactionModel,
            satisfactionData.Schema,
            Path.Combine(temporaryRoot.Path, "source", "Satisfaction"),
            "initial.zip");
        var satisfactionTargetDirectory = Path.Combine(modelsRoot, "Satisfaction");
        var satisfactionStage = await PreparePublicationAsync(
            temporaryRoot.Path,
            "Satisfaction",
            satisfactionSource,
            satisfactionTargetDirectory,
            version: 1,
            trainingSamples: satisfactionRows.Length,
            SatisfactionPipeline.FinalFeatureNames,
            typeof(SatisfactionData));
        publisher.Publish(satisfactionStage, satisfactionTargetDirectory);

        var runtime = new ModelProvider(
            mlContext,
            Options.Create(new MlOptions { ModelsBasePath = modelsRoot }),
            NullLogger<ModelProvider>.Instance);
        await runtime.InitializeAsync();

        var slaResult = runtime.Predict<SlaRiskData, SlaRiskPrediction>("SlaRisk", slaRows[0]);
        var satisfactionResult = runtime.Predict<SatisfactionData, SatisfactionPrediction>(
            "Satisfaction",
            satisfactionRows[0]);
        Assert.Equal(1, slaResult.Metadata.Version);
        Assert.Equal(1, satisfactionResult.Metadata.Version);
        Assert.Equal(
            await ComputeSha256Async(Path.Combine(slaTargetDirectory, "model.zip")),
            slaResult.Metadata.FileHashSha256);
        Assert.Equal(
            await ComputeSha256Async(Path.Combine(satisfactionTargetDirectory, "model.zip")),
            satisfactionResult.Metadata.FileHashSha256);
    }

    [Fact]
    public async Task Runtime_ActivatedCandidateMetadataUsesPublishedPathAfterStagingIsRemoved()
    {
        using var temporaryRoot = TemporaryModelRoot.Create();
        var mlContext = CreateMlContext();
        var rows = CreateSlaRiskRows(invertLabel: false);
        var data = mlContext.Data.LoadFromEnumerable(rows);
        var model = new SlaRiskPipeline(Options.Create(CreateTestOptions()))
            .BuildPipeline(mlContext)
            .Fit(data);
        var sourceModel = SaveModel(
            mlContext,
            model,
            data.Schema,
            Path.Combine(temporaryRoot.Path, "source", "runtime-path"),
            "candidate.zip");
        var modelsRoot = Path.Combine(temporaryRoot.Path, "Models");
        var targetDirectory = Path.Combine(modelsRoot, "SlaRisk");
        Directory.CreateDirectory(Path.GetDirectoryName(targetDirectory)!);
        var stagedDirectory = await PreparePublicationAsync(
            temporaryRoot.Path,
            "SlaRisk",
            sourceModel,
            targetDirectory,
            version: 2,
            trainingSamples: rows.Length,
            SlaRiskPipeline.FinalFeatureNames,
            typeof(SlaRiskData));
        var stagingRoot = Directory.GetParent(stagedDirectory)!.FullName;
        var stagedModelPath = Path.Combine(stagedDirectory, "model.zip");
        var stagedMetadataPath = Path.Combine(stagedDirectory, "metadata.json");
        var runtime = new ModelProvider(
            mlContext,
            Options.Create(new MlOptions { ModelsBasePath = modelsRoot }),
            NullLogger<ModelProvider>.Instance);

        using var candidate = await runtime.PrepareCandidateAsync("SlaRisk", stagedModelPath);
        var publisher = CreatePublisher();
        publisher.Publish(stagedDirectory, targetDirectory);
        Directory.Delete(stagingRoot, recursive: true);

        runtime.ActivateCandidate(candidate);

        var metadata = runtime.GetMetadata("SlaRisk")
            ?? throw new InvalidDataException("Activated SLA model metadata was unavailable.");
        var canonicalArtifactPath = Path.GetFullPath(Path.Combine(targetDirectory, "model.zip"));
        var diagnosticArtifactPath = Path.IsPathRooted(metadata.ModelPath)
            ? metadata.ModelPath
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, metadata.ModelPath));
        var canonicalMetadataPath = Path.Combine(targetDirectory, "metadata.json");
        var canonicalMetadataJson = await File.ReadAllTextAsync(canonicalMetadataPath);
        var canonicalMetadata = JsonSerializer.Deserialize<ModelMetadata>(canonicalMetadataJson)
            ?? throw new InvalidDataException("Published SLA metadata could not be read.");
        var prediction = runtime.Predict<SlaRiskData, SlaRiskPrediction>("SlaRisk", rows[0]);

        Assert.False(Directory.Exists(stagingRoot));
        Assert.False(File.Exists(stagedModelPath));
        Assert.False(File.Exists(stagedMetadataPath));
        Assert.Equal(canonicalArtifactPath, Path.GetFullPath(metadata.ModelPath!));
        Assert.Equal(canonicalArtifactPath, Path.GetFullPath(metadata.RuntimeCanonicalArtifact));
        Assert.True(File.Exists(diagnosticArtifactPath));
        Assert.Equal(await ComputeSha256Async(canonicalArtifactPath), metadata.FileHashSha256);
        Assert.Equal(canonicalMetadata.FileHashSha256, metadata.FileHashSha256);
        Assert.Equal(canonicalMetadata.MetadataSHA256, metadata.MetadataSHA256);
        Assert.Equal(
            $"{metadata.Version}:{metadata.FileHashSha256}:{metadata.MetadataSHA256}",
            prediction.GenerationId);
        Assert.Equal(metadata.FileHashSha256, prediction.Metadata.FileHashSha256);
        Assert.Equal(canonicalArtifactPath, Path.GetFullPath(prediction.Metadata.ModelPath!));
    }

    [Fact]
    public async Task Runtime_InvalidCandidateLeavesCurrentGenerationActive()
    {
        using var temporaryRoot = TemporaryModelRoot.Create();
        var (runtime, targetDirectory, probe, firstPrediction) =
            await CreateActiveSlaRuntimeAsync(temporaryRoot);

        var secondRows = CreateSlaRiskRows(invertLabel: true);
        var modelContext = CreateMlContext();
        var secondData = modelContext.Data.LoadFromEnumerable(secondRows);
        var secondModel = new SlaRiskPipeline(Options.Create(CreateTestOptions()))
            .BuildPipeline(modelContext)
            .Fit(secondData);
        var secondSource = SaveModel(
            modelContext,
            secondModel,
            secondData.Schema,
            Path.Combine(temporaryRoot.Path, "source", "invalid-candidate"),
            "second.zip");
        var stagedDirectory = await PreparePublicationAsync(
            temporaryRoot.Path,
            "SlaRisk",
            secondSource,
            targetDirectory,
            version: 2,
            trainingSamples: secondRows.Length,
            SlaRiskPipeline.FinalFeatureNames,
            typeof(SlaRiskData));
        File.WriteAllText(Path.Combine(stagedDirectory, "metadata.json"), "{ invalid json");

        await Assert.ThrowsAsync<SmartTickets.ML.Exceptions.MlTrainingException>(() =>
            runtime.PrepareCandidateAsync(
                "SlaRisk",
                Path.Combine(stagedDirectory, "model.zip")));

        var current = runtime.Predict<SlaRiskData, SlaRiskPrediction>("SlaRisk", probe);
        Assert.True(SamePrediction(firstPrediction.Prediction, current.Prediction));
        Assert.Equal(firstPrediction.Metadata.FileHashSha256, current.Metadata.FileHashSha256);
    }

    [Fact]
    public async Task Runtime_PublicationFailureDoesNotActivatePreparedCandidate()
    {
        using var temporaryRoot = TemporaryModelRoot.Create();
        var (runtime, targetDirectory, probe, firstPrediction) =
            await CreateActiveSlaRuntimeAsync(temporaryRoot);

        var secondRows = CreateSlaRiskRows(invertLabel: true);
        var modelContext = CreateMlContext();
        var secondData = modelContext.Data.LoadFromEnumerable(secondRows);
        var secondModel = new SlaRiskPipeline(Options.Create(CreateTestOptions()))
            .BuildPipeline(modelContext)
            .Fit(secondData);
        var secondSource = SaveModel(
            modelContext,
            secondModel,
            secondData.Schema,
            Path.Combine(temporaryRoot.Path, "source", "failed-publication"),
            "second.zip");
        var stagedDirectory = await PreparePublicationAsync(
            temporaryRoot.Path,
            "SlaRisk",
            secondSource,
            targetDirectory,
            version: 2,
            trainingSamples: secondRows.Length,
            SlaRiskPipeline.FinalFeatureNames,
            typeof(SlaRiskData));

        using var candidate = await runtime.PrepareCandidateAsync(
            "SlaRisk",
            Path.Combine(stagedDirectory, "model.zip"));
        var publisher = new ModelDirectoryPublisher(
            new FailStagedDirectoryMoveFileSystem(),
            NullLogger.Instance);
        Assert.Throws<IOException>(() => publisher.Publish(stagedDirectory, targetDirectory));

        var current = runtime.Predict<SlaRiskData, SlaRiskPrediction>("SlaRisk", probe);
        Assert.True(SamePrediction(firstPrediction.Prediction, current.Prediction));
        Assert.Equal(firstPrediction.Metadata.FileHashSha256, current.Metadata.FileHashSha256);
        Assert.True(File.Exists(Path.Combine(targetDirectory, "model.zip")));
        Assert.Equal(
            firstPrediction.Metadata.FileHashSha256,
            await ComputeSha256Async(Path.Combine(targetDirectory, "model.zip")));
    }

    [Fact]
    public async Task Publisher_RestoresPreviousFilesWhenActivationFailsAfterDiskInstall()
    {
        using var temporaryRoot = TemporaryModelRoot.Create();
        var (_, targetDirectory, _, firstPrediction) = await CreateActiveSlaRuntimeAsync(temporaryRoot);
        var stagedDirectory = Path.Combine(temporaryRoot.Path, "activation-failure-stage");
        Directory.CreateDirectory(stagedDirectory);
        await File.WriteAllTextAsync(Path.Combine(stagedDirectory, "model.zip"), "candidate");
        await File.WriteAllTextAsync(Path.Combine(stagedDirectory, "metadata.json"), "{}");

        var publisher = CreatePublisher();

        Assert.Throws<InvalidOperationException>(() =>
            publisher.Publish(
                stagedDirectory,
                targetDirectory,
                () => throw new InvalidOperationException("Activation failed.")));

        Assert.Equal(
            firstPrediction.Metadata.FileHashSha256,
            await ComputeSha256Async(Path.Combine(targetDirectory, "model.zip")));
        Assert.True(File.Exists(Path.Combine(targetDirectory, "metadata.json")));
    }

    [Fact]
    public async Task Runtime_ConcurrentPredictionsRemainGenerationConsistentDuringActivation()
    {
        using var temporaryRoot = TemporaryModelRoot.Create();
        var (runtime, targetDirectory, probe, firstPrediction) =
            await CreateActiveSlaRuntimeAsync(temporaryRoot);
        var modelContext = CreateMlContext();
        var secondRows = CreateSlaRiskRows(invertLabel: true);
        var secondData = modelContext.Data.LoadFromEnumerable(secondRows);
        var secondModel = new SlaRiskPipeline(Options.Create(CreateTestOptions()))
            .BuildPipeline(modelContext)
            .Fit(secondData);
        var secondSource = SaveModel(
            modelContext,
            secondModel,
            secondData.Schema,
            Path.Combine(temporaryRoot.Path, "source", "concurrent"),
            "second.zip");
        var stagedDirectory = await PreparePublicationAsync(
            temporaryRoot.Path,
            "SlaRisk",
            secondSource,
            targetDirectory,
            version: 2,
            trainingSamples: secondRows.Length,
            SlaRiskPipeline.FinalFeatureNames,
            typeof(SlaRiskData));
        using var candidate = await runtime.PrepareCandidateAsync(
            "SlaRisk",
            Path.Combine(stagedDirectory, "model.zip"));

        var sourceModel = modelContext.Model.Load(secondSource, out _);
        using var secondEngine = modelContext.Model.CreatePredictionEngine<SlaRiskData, SlaRiskPrediction>(sourceModel);
        var secondExpected = secondEngine.Predict(probe);
        Assert.False(SamePrediction(firstPrediction.Prediction, secondExpected));
        CreatePublisher().Publish(stagedDirectory, targetDirectory);
        var secondArtifactHash = await ComputeSha256Async(Path.Combine(targetDirectory, "model.zip"));

        using var start = new ManualResetEventSlim(false);
        var workers = Enumerable.Range(0, 4)
            .Select(_ => Task.Run(() =>
            {
                start.Wait();
                return Enumerable.Range(0, 250)
                    .Select(_ => runtime.Predict<SlaRiskData, SlaRiskPrediction>("SlaRisk", probe))
                    .ToArray();
            }))
            .ToArray();
        start.Set();
        runtime.ActivateCandidate(candidate);
        var results = (await Task.WhenAll(workers)).SelectMany(result => result).ToArray();

        Assert.NotEmpty(results);
        Assert.All(results, result =>
        {
            if (string.Equals(
                    result.Metadata.FileHashSha256,
                    firstPrediction.Metadata.FileHashSha256,
                    StringComparison.OrdinalIgnoreCase))
            {
                Assert.True(SamePrediction(firstPrediction.Prediction, result.Prediction));
            }
            else
            {
                Assert.Equal(secondArtifactHash, result.Metadata.FileHashSha256);
                Assert.True(SamePrediction(secondExpected, result.Prediction));
            }
        });
    }

    [Fact]
    public async Task Runtime_BoundsRetainedEnginesAndDisposesActiveGenerationAtShutdown()
    {
        using var temporaryRoot = TemporaryModelRoot.Create();
        var (runtime, _, probe, _) = await CreateActiveSlaRuntimeAsync(temporaryRoot);

        Parallel.For(
            0,
            128,
            _ => runtime.Predict<SlaRiskData, SlaRiskPrediction>("SlaRisk", probe));

        Assert.InRange(runtime.GetRetainedPredictionEngineCount("SlaRisk"), 0, 8);

        runtime.Dispose();

        Assert.Equal(0, runtime.GetRetainedPredictionEngineCount("SlaRisk"));
        Assert.Throws<ObjectDisposedException>(
            () => runtime.Predict<SlaRiskData, SlaRiskPrediction>("SlaRisk", probe));
    }

    [Fact]
    public async Task Runtime_RetiresOldGenerationAfterCapturedRequestReleasesIt()
    {
        using var temporaryRoot = TemporaryModelRoot.Create();
        var (runtime, targetDirectory, probe, _) = await CreateActiveSlaRuntimeAsync(temporaryRoot);
        using var runtimeDisposal = runtime;
        runtime.Predict<SlaRiskData, SlaRiskPrediction>("SlaRisk", probe);

        var acquireGeneration = typeof(ModelProvider).GetMethod(
            "AcquireGeneration",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(acquireGeneration);
        var oldGeneration = acquireGeneration!.Invoke(runtime, ["SlaRisk"]);
        Assert.NotNull(oldGeneration);
        var generationType = oldGeneration!.GetType();
        var retainedCount = generationType.GetProperty("RetainedEngineCount");
        var release = generationType.GetMethod("Release");
        Assert.NotNull(retainedCount);
        Assert.NotNull(release);
        Assert.InRange((int)retainedCount!.GetValue(oldGeneration)!, 1, 8);

        var modelContext = CreateMlContext();
        var secondRows = CreateSlaRiskRows(invertLabel: true);
        var secondData = modelContext.Data.LoadFromEnumerable(secondRows);
        var secondModel = new SlaRiskPipeline(Options.Create(CreateTestOptions()))
            .BuildPipeline(modelContext)
            .Fit(secondData);
        var secondSource = SaveModel(
            modelContext,
            secondModel,
            secondData.Schema,
            Path.Combine(temporaryRoot.Path, "source", "retirement"),
            "second.zip");
        var stagedDirectory = await PreparePublicationAsync(
            temporaryRoot.Path,
            "SlaRisk",
            secondSource,
            targetDirectory,
            version: 2,
            trainingSamples: secondRows.Length,
            SlaRiskPipeline.FinalFeatureNames,
            typeof(SlaRiskData));
        using var candidate = await runtime.PrepareCandidateAsync(
            "SlaRisk",
            Path.Combine(stagedDirectory, "model.zip"));

        CreatePublisher().Publish(stagedDirectory, targetDirectory);
        runtime.ActivateCandidate(candidate);

        Assert.InRange((int)retainedCount.GetValue(oldGeneration)!, 1, 8);
        release!.Invoke(oldGeneration, null);
        Assert.Equal(0, (int)retainedCount.GetValue(oldGeneration)!);
    }

    private static async Task<(
        ModelProvider Runtime,
        string TargetDirectory,
        SlaRiskData Probe,
        ModelPredictionResult<SlaRiskPrediction> FirstPrediction)> CreateActiveSlaRuntimeAsync(
        TemporaryModelRoot temporaryRoot)
    {
        var mlContext = CreateMlContext();
        var rows = CreateSlaRiskRows(invertLabel: false);
        var dataView = mlContext.Data.LoadFromEnumerable(rows);
        var pipeline = new SlaRiskPipeline(Options.Create(CreateTestOptions()));
        var model = pipeline.BuildPipeline(mlContext).Fit(dataView);
        var sourcePath = SaveModel(
            mlContext,
            model,
            dataView.Schema,
            Path.Combine(temporaryRoot.Path, "source", "active-sla"),
            "first.zip");
        var targetDirectory = Path.Combine(temporaryRoot.Path, "Models", "SlaRisk");
        Directory.CreateDirectory(Path.GetDirectoryName(targetDirectory)!);
        var stagedDirectory = await PreparePublicationAsync(
            temporaryRoot.Path,
            "SlaRisk",
            sourcePath,
            targetDirectory,
            version: 1,
            trainingSamples: rows.Length,
            SlaRiskPipeline.FinalFeatureNames,
            typeof(SlaRiskData));
        CreatePublisher().Publish(stagedDirectory, targetDirectory);

        var runtime = new ModelProvider(
            mlContext,
            Options.Create(new MlOptions { ModelsBasePath = Path.Combine(temporaryRoot.Path, "Models") }),
            NullLogger<ModelProvider>.Instance);
        using var candidate = await runtime.PrepareCandidateAsync(
            "SlaRisk",
            Path.Combine(targetDirectory, "model.zip"));
        runtime.ActivateCandidate(candidate);
        var probe = rows[0];
        var prediction = runtime.Predict<SlaRiskData, SlaRiskPrediction>("SlaRisk", probe);
        return (runtime, targetDirectory, probe, prediction);
    }

    internal static MLContext CreateMlContext()
    {
        var mlContext = new MLContext(seed: 42);
        mlContext.ComponentCatalog.RegisterAssembly(typeof(SlaRiskPipeline).Assembly);
        return mlContext;
    }

    internal static MlOptions CreateTestOptions()
    {
        var options = new MlOptions();
        options.SlaRisk.Hyperparameters["numberOfTrees"] = 16;
        options.SlaRisk.Hyperparameters["numberOfLeaves"] = 4;
        options.SlaRisk.Hyperparameters["minimumExampleCountPerLeaf"] = 1;
        options.SlaRisk.Hyperparameters["featureFraction"] = 1.0;
        options.SlaRisk.Hyperparameters["seed"] = 42;
        options.Satisfaction.Hyperparameters["numberOfTrees"] = 8;
        options.Satisfaction.Hyperparameters["numberOfLeaves"] = 4;
        options.Satisfaction.Hyperparameters["minimumExampleCountPerLeaf"] = 1;
        options.Satisfaction.Hyperparameters["seed"] = 42;
        return options;
    }

    internal static SlaRiskData[] CreateSlaRiskRows(bool invertLabel)
    {
        return Enumerable.Range(0, 64)
            .Select(index =>
            {
                var positive = index % 2 == 0;
                return new SlaRiskData
                {
                    CategorieId = 1,
                    Priorite = positive ? 1f : 0f,
                    CompanyId = 1,
                    InterventionId = 1,
                    JourSemaineSin = 0.5f,
                    JourSemaineCos = 0.5f,
                    MoisSin = 0.5f,
                    MoisCos = 0.5f,
                    HeureSin = 0.5f,
                    HeureCos = 0.5f,
                    AgentVelocity = 1f,
                    AgentOpenTickets = 1f,
                    AgentAvgResolutionMin = 10f,
                    AgentExperience = 1f,
                    AgentType = "synthetic",
                    AgentRating = 4f,
                    CollaborateursVelocity = 1f,
                    CollaborateursAvgResolutionMin = 10f,
                    CollaborateursOpenTickets = 1f,
                    CollaborateursExperience = 1f,
                    CollaborateursTempsPasseMoyen = 10f,
                    CollaborateursCoutHoraireMoyen = 1f,
                    CollaborateursRatingMoyen = 4f,
                    CollaborateursSeniorRatio = 0.5f,
                    NbCollaborateurs = 1f,
                    DureeEstimeeMinutes = 30f,
                    CoutHoraireAgent = 1f,
                    PrixForfaitaire = 5f,
                    SecteurEntreprise = "synthetic",
                    MaxHeuresTraitementTicket = 24f,
                    AgeMinutes = 60f,
                    ElapsedSlaRatio = 0.5f,
                    RemainingSlaMinutes = 660f,
                    SampleWeight = 1f,
                    SlaDepasse = positive ^ invertLabel,
                    DateCreation = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(index),
                    TicketId = index + 1,
                    AsOf = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc),
                    LandmarkPct = 0.5f,
                    DatasetSplit = 0,
                    ObservationType = SlaRiskDatasetContract.ObservationType
                };
            })
            .ToArray();
    }

    internal static SatisfactionData[] CreateSatisfactionRows(float note)
    {
        return Enumerable.Range(0, 64)
            .Select(index => new SatisfactionData
            {
                CategorieId = 1,
                Priorite = index % 2,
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
                DureeEstimeeMinutes = 30f,
                PrixForfaitaire = 5f,
                SecteurEntreprise = "synthetic",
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
                Note = note,
                DateCreation = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(index),
                TicketId = index + 1
            })
            .ToArray();
    }

    internal static string SaveModel(
        MLContext mlContext,
        ITransformer model,
        DataViewSchema inputSchema,
        string sourceDirectory,
        string fileName)
    {
        Directory.CreateDirectory(sourceDirectory);
        var modelPath = Path.Combine(sourceDirectory, fileName);
        using var stream = File.Create(modelPath);
        mlContext.Model.Save(model, inputSchema, stream);
        return modelPath;
    }

    internal static async Task<string> PreparePublicationAsync(
        string temporaryRoot,
        string modelName,
        string sourceModelPath,
        string targetDirectory,
        int version,
        int trainingSamples,
        IReadOnlyList<string> featureNames,
        Type inputType)
    {
        var stagedDirectory = Path.Combine(
            temporaryRoot,
            $".publish-{Guid.NewGuid():N}",
            modelName);
        Directory.CreateDirectory(stagedDirectory);
        var stagedModelPath = Path.Combine(stagedDirectory, "model.zip");
        File.Copy(sourceModelPath, stagedModelPath);
        var artifactHash = await ComputeSha256Async(stagedModelPath);
        var metadata = new ModelMetadata
        {
            Name = modelName,
            Algorithm = modelName == "SlaRisk"
                ? "Test-only FastForest binary classification"
                : "Test-only FastForest regression",
            IsLoaded = false,
            TrainedOn = new DateTime(2026, 10, 24, 0, 0, 0, DateTimeKind.Utc),
            TrainingSamples = trainingSamples,
            ModelPath = Path.Combine(targetDirectory, "model.zip"),
            FileSizeBytes = new FileInfo(stagedModelPath).Length,
            FileHashSha256 = artifactHash,
            Version = version,
            FeatureSchemaVersion = FeatureSchemaVersioning.GetVersion(inputType),
            ModelInputContractHash = FeatureSchemaVersioning.GetHash(inputType),
            FeatureNames = featureNames,
            FeatureCount = featureNames.Count,
            DecisionThreshold = modelName == "SlaRisk" ? 0.5d : null
        };
        var stagedMetadataPath = Path.Combine(stagedDirectory, "metadata.json");
        await MetadataGenerator.GenerateAndPersistMetadataAsync(metadata, stagedMetadataPath);
        var persistedMetadata = JsonSerializer.Deserialize<ModelMetadata>(
            await File.ReadAllTextAsync(stagedMetadataPath))
            ?? throw new InvalidDataException($"Generated metadata for {modelName} could not be read back.");
        var manifest = new
        {
            trainingRunId = Guid.NewGuid().ToString("N"),
            trainingBatchId = Guid.NewGuid().ToString("N"),
            modelName,
            datasetIdentity = $"rows:{trainingSamples}",
            artifactHash,
            metadataHash = persistedMetadata.MetadataSHA256,
            lifecycle = persistedMetadata.Lifecycle,
            decision = persistedMetadata.Decision
        };
        await File.WriteAllTextAsync(
            Path.Combine(stagedDirectory, "manifest.json"),
            JsonSerializer.Serialize(manifest));
        return stagedDirectory;
    }

    private static async Task VerifyPublishedMetadataAsync<TInput>(
        string modelPath,
        string metadataPath,
        string modelName)
    {
        var modelHash = await ComputeSha256Async(modelPath);
        var json = File.ReadAllText(metadataPath);
        var metadata = JsonSerializer.Deserialize<ModelMetadata>(json)
            ?? throw new InvalidDataException($"Published metadata for {modelName} could not be read.");

        Assert.Equal(modelName, metadata.Name);
        Assert.Equal(modelHash, metadata.FileHashSha256);
        Assert.Equal(MetadataGenerator.ComputeCanonicalMetadataHashFromJson(json), metadata.MetadataSHA256);
        Assert.Equal(FeatureSchemaVersioning.GetVersion(typeof(TInput)), metadata.FeatureSchemaVersion);
        Assert.Equal(FeatureSchemaVersioning.GetHash(typeof(TInput)), metadata.ModelInputContractHash);
        Assert.NotEmpty(metadata.FeatureNames);
    }

    private static async Task<string> ComputeSha256Async(string path)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 4096,
            useAsync: true);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream));
    }

    private static ModelDirectoryPublisher CreatePublisher() =>
        new(new PhysicalModelFileSystem(), NullLogger.Instance);

    private sealed class FailStagedDirectoryMoveFileSystem : IModelFileSystem
    {
        private int _moveCount;

        public bool DirectoryExists(string path) => Directory.Exists(path);

        public void MoveDirectory(string source, string destination)
        {
            if (Interlocked.Increment(ref _moveCount) == 2)
                throw new IOException("Injected staged model publication failure.");

            Directory.Move(source, destination);
        }

        public void DeleteDirectory(string path, bool recursive)
            => Directory.Delete(path, recursive);
    }

    private static async Task<TPrediction> ObservePredictionAsync<TPrediction>(
        Func<TPrediction> predict,
        string expectedDescription,
        Func<TPrediction, string> format)
        where TPrediction : class
    {
        var stopwatch = Stopwatch.StartNew();
        TPrediction? lastPrediction = default;
        IOException? lastIoException = null;

        while (stopwatch.Elapsed < RefreshTimeout)
        {
            try
            {
                lastPrediction = predict();
            }
            catch (IOException exception)
            {
                lastIoException = exception;
            }

            await Task.Delay(PollInterval);
        }

        return lastPrediction
            ?? throw new XunitException(
                $"Prediction pool returned no prediction while observing {expectedDescription} for {RefreshTimeout}. " +
                $"Last transient I/O error: {(lastIoException is null ? "<none>" : $"{lastIoException.GetType().Name}: {lastIoException.Message}")}.");
    }

    private static bool SamePrediction(SlaRiskPrediction left, SlaRiskPrediction right) =>
        left.SlaDepasse == right.SlaDepasse
        && NearlyEqual(left.ProbabiliteDepassement, right.ProbabiliteDepassement)
        && NearlyEqual(left.Score, right.Score);

    private static bool SamePrediction(SatisfactionPrediction left, SatisfactionPrediction right) =>
        NearlyEqual(left.NotePredite, right.NotePredite);

    private static bool NearlyEqual(float left, float right) =>
        float.IsFinite(left) && float.IsFinite(right) && Math.Abs(left - right) <= 0.00001f;

    private static string Format(SlaRiskPrediction prediction) =>
        $"(label={prediction.SlaDepasse}, probability={prediction.ProbabiliteDepassement:R}, score={prediction.Score:R})";

    private static string Format(SatisfactionPrediction prediction) =>
        $"(score={prediction.NotePredite:R})";

    private sealed class TemporaryModelRoot : IDisposable
    {
        private const string DirectoryPrefix = "SmartTickets-PredictionPoolRefresh-";
        private const string OwnerFileName = ".owner";
        private readonly string _ownerToken;

        public string Path { get; }

        private TemporaryModelRoot(string path, string ownerToken)
        {
            Path = path;
            _ownerToken = ownerToken;
        }

        public static TemporaryModelRoot Create()
        {
            var path = System.IO.Path.Combine(
                System.IO.Path.GetFullPath(System.IO.Path.GetTempPath()),
                $"{DirectoryPrefix}{Guid.NewGuid():N}");
            if (Directory.Exists(path) || File.Exists(path))
                throw new IOException($"Refusing to reuse an existing temporary test path: {path}");

            Directory.CreateDirectory(path);
            var ownerToken = Guid.NewGuid().ToString("N");
            File.WriteAllText(System.IO.Path.Combine(path, OwnerFileName), ownerToken);
            return new TemporaryModelRoot(path, ownerToken);
        }

        public void Dispose()
        {
            var fullPath = System.IO.Path.GetFullPath(Path);
            var tempPath = System.IO.Path.GetFullPath(System.IO.Path.GetTempPath());
            var parentPath = Directory.GetParent(fullPath)?.FullName;
            var normalizedTempPath = System.IO.Path.TrimEndingDirectorySeparator(tempPath);
            var normalizedParentPath = parentPath is null
                ? null
                : System.IO.Path.TrimEndingDirectorySeparator(parentPath);
            var markerPath = System.IO.Path.Combine(fullPath, OwnerFileName);

            if (!string.Equals(normalizedParentPath, normalizedTempPath, StringComparison.OrdinalIgnoreCase)
                || !System.IO.Path.GetFileName(fullPath).StartsWith(DirectoryPrefix, StringComparison.Ordinal)
                || !File.Exists(markerPath)
                || !string.Equals(File.ReadAllText(markerPath), _ownerToken, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Refusing to clean a temporary directory not owned by this test: {fullPath}");
            }

            Directory.Delete(fullPath, recursive: true);
        }
    }
}
