using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.ML;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Training.Trainers;
using SmartTickets.ML.Training;
using SmartTickets.ML.Training.Pipelines;
using SmartTickets.ML.Caching;
using SmartTickets.ML.Provenance;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Training.Evaluation;
using Xunit;

namespace SmartTickets.Tests.ML
{
    public class TrainerMetadataGenerationIntegrationTests
    {
        [Fact]
        public async Task TrainerService_Save_Uses_MetadataGenerator_RoundTrip()
        {
            // Arrange: minimal MLContext and a tiny synthetic pipeline/data to trigger SaveModelAsync path.
            using var temporaryRoot = TemporaryTestDirectory.Create();
            var mlContext = new MLContext(seed: 42);

            var options = Options.Create(new MlOptions
            {
                ModelsBasePath = System.IO.Path.Combine(temporaryRoot.Path, "models"),
                ReportsPath = System.IO.Path.Combine(temporaryRoot.Path, "reports"),
                ValidationFraction = 0.10,
                FinalTestFraction = 0.10,
                RandomSeed = 42
            });

            // Minimal no-op model provider and dataset provider stubs
            var modelProvider = new InMemoryModelProvider();
            var trainer = new TrainerService(
                mlContext,
                modelProvider,
                options,
                NullLogger<TrainerService>.Instance,
                new CalibrationMonitor(NullLogger<CalibrationMonitor>.Instance),
                modelGenerationRuntime: new TestModelGenerationRuntime());

            var pipeline = new MinimalTestPipeline(options.Value);

            // Create tiny IDataView with required fields for pipeline.InputType by loading from enumerable
            var rows = pipeline.GenerateMinimalTrainingRows().Cast<TestRow>();
            var dataView = mlContext.Data.LoadFromEnumerable(rows);
            var runContext = new TrainingRunContext
            {
                ModelName = pipeline.ModelName,
                TrainingSourceGitHead = "current-head",
                TrainingSourceGitBranch = "current-branch",
                TrainingSourceDirty = true,
                TrainingSourceFilesSha256 = new string('B', 64),
                TrainingSourceFileParityStatus = "SOURCE_FILE_PARITY_VERIFIED",
                TrainingSourceExpectedFileCount = 77,
                TrainingSourceVerifiedFileCount = 77,
                TrainingSourceSnapshotPath = "Diagnostics/ML/SlaRisk/release/source-snapshot/frozen.json",
                TrainingSourceSnapshotSha256 = new string('A', 64),
                TrainingSourceSnapshotTimestampUtc = DateTimeOffset.Parse("2026-09-27T21:29:32Z"),
                TrainingSourceSnapshotStatus = "PRE_TRAINING_SOURCE_FREEZE_COMPLETE",
                TrainingSourceSnapshotGitHead = "frozen-head",
                TrainingSourceSnapshotGitBranch = "frozen-branch",
                TrainingSourceSnapshotDirty = false
            };

            // Act: call TrainAsync which will call SaveModelAsync when pass quality gates
            var ex = await Record.ExceptionAsync(async () => await trainer.TrainAsync(
                pipeline, dataView, CancellationToken.None, runContext));

            // Assert: no unexpected exception from metadata generation (if metadata generator throws, TrainAsync should propagate)
            Assert.Null(ex);

            // Verify that metadata file exists and contains MetadataSHA256 and recomputed canonical equals recorded
            var modelPath = System.IO.Path.Combine(options.Value.ModelsBasePath, "unit_test_minimal", "model.zip");
            var metadataPath = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(modelPath) ?? options.Value.ModelsBasePath, "metadata.json");
            Assert.True(System.IO.File.Exists(metadataPath), "Metadata file not created by TrainerService save path.");

            var json = await System.IO.File.ReadAllTextAsync(metadataPath);
            Assert.Contains("MetadataSHA256", json);

            var recomputed = MetadataGenerator.ComputeCanonicalMetadataHashFromJson(json);
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var recorded = doc.RootElement.GetProperty("MetadataSHA256").GetString();
            Assert.Equal(recorded, recomputed, ignoreCase: true);
            var savedMetadata = System.Text.Json.JsonSerializer.Deserialize<ModelMetadata>(json)!;
            Assert.Equal(runContext.TrainingSourceSnapshotSha256, savedMetadata.TrainingSourceSnapshotSha256);
            Assert.Equal(runContext.TrainingSourceSnapshotPath, savedMetadata.TrainingSourceSnapshotPath);
            Assert.Equal(runContext.TrainingSourceSnapshotTimestampUtc, savedMetadata.TrainingSourceSnapshotTimestampUtc);
            Assert.Equal(runContext.TrainingSourceSnapshotGitHead, savedMetadata.TrainingSourceSnapshotGitHead);
            Assert.Equal(runContext.TrainingSourceSnapshotGitBranch, savedMetadata.TrainingSourceSnapshotGitBranch);
            Assert.Equal(runContext.TrainingSourceSnapshotDirty, savedMetadata.TrainingSourceSnapshotDirty);
            Assert.Equal(runContext.TrainingSourceFileParityStatus, savedMetadata.TrainingSourceFileParityStatus);
            Assert.Equal(runContext.TrainingSourceExpectedFileCount, savedMetadata.TrainingSourceExpectedFileCount);
            Assert.Equal(runContext.TrainingSourceVerifiedFileCount, savedMetadata.TrainingSourceVerifiedFileCount);
            Assert.Equal(runContext.TrainingSourceGitHead, savedMetadata.TrainingSourceGitHead);
            Assert.Equal(runContext.TrainingSourceGitBranch, savedMetadata.TrainingSourceGitBranch);
            Assert.Equal(runContext.TrainingSourceDirty, savedMetadata.TrainingSourceDirty);
            Assert.Equal(runContext.TrainingSourceFilesSha256, savedMetadata.TrainingSourceFilesSha256);
            Assert.NotEqual(savedMetadata.TrainingSourceGitHead, savedMetadata.TrainingSourceSnapshotGitHead);
            Assert.NotEqual(savedMetadata.TrainingSourceDirty, savedMetadata.TrainingSourceSnapshotDirty);

        }

        // Minimal InMemoryModelProvider and MinimalTestPipeline implementations
        private class InMemoryModelProvider : IModelProvider
        {
            public Task<ITransformer> GetModelAsync(string modelName) => Task.FromException<ITransformer>(new NotImplementedException());
            public Task ReloadModelAsync(string modelName) => Task.CompletedTask;
            public bool IsModelAvailable(string modelName) => false;
            public ModelMetadata? GetMetadata(string modelName) => null;
            public void RecordInference(string modelName, bool fromCache, double durationMs) { }
        }

        private sealed class TestModelGenerationRuntime : IModelGenerationRuntime
        {
            public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
            public Task<IDisposable> AcquireModelUpdateLockAsync(string modelName, CancellationToken cancellationToken = default)
                => Task.FromResult<IDisposable>(new NoopDisposable());
            public Task<IPreparedModelGeneration> PrepareCandidateAsync(string modelName, string modelPath, CancellationToken cancellationToken = default)
                => Task.FromResult<IPreparedModelGeneration>(new PreparedCandidate(modelName));
            public void ActivateCandidate(IPreparedModelGeneration candidate) { }
            public ModelPredictionResult<TPrediction> Predict<TInput, TPrediction>(string modelName, TInput input)
                where TInput : class
                where TPrediction : class, new()
                => throw new NotSupportedException();
            public ModelMetadata? GetMetadata(string modelName) => null;
            public bool IsModelAvailable(string modelName) => false;
            public Task<ITransformer> GetModelAsync(string modelName)
                => Task.FromException<ITransformer>(new NotSupportedException());
            public void RecordInference(string modelName, bool fromCache, double durationMs) { }
        }

        private sealed class PreparedCandidate(string modelName) : IPreparedModelGeneration
        {
            public string ModelName { get; } = modelName;
            public void Dispose() { }
        }

        private sealed class NoopDisposable : IDisposable
        {
            public void Dispose() { }
        }

        private sealed class TemporaryTestDirectory : IDisposable
        {
            private const string Prefix = "SmartTickets-TrainerMetadata-";
            private readonly string _marker;

            private TemporaryTestDirectory(string path, string marker)
            {
                Path = path;
                _marker = marker;
            }

            public string Path { get; }

            public static TemporaryTestDirectory Create()
            {
                var path = System.IO.Path.Combine(
                    System.IO.Path.GetFullPath(System.IO.Path.GetTempPath()),
                    $"{Prefix}{Guid.NewGuid():N}");
                if (Directory.Exists(path) || File.Exists(path))
                    throw new IOException($"Refusing to reuse existing test directory '{path}'.");

                Directory.CreateDirectory(path);
                var marker = Guid.NewGuid().ToString("N");
                File.WriteAllText(System.IO.Path.Combine(path, ".owner"), marker);
                return new TemporaryTestDirectory(path, marker);
            }

            public void Dispose()
            {
                var root = System.IO.Path.GetFullPath(Path);
                var temp = System.IO.Path.TrimEndingDirectorySeparator(
                    System.IO.Path.GetFullPath(System.IO.Path.GetTempPath()));
                var parent = Directory.GetParent(root)?.FullName;
                var markerPath = System.IO.Path.Combine(root, ".owner");
                if (!string.Equals(
                        parent is null ? null : System.IO.Path.TrimEndingDirectorySeparator(parent),
                        temp,
                        StringComparison.OrdinalIgnoreCase)
                    || !System.IO.Path.GetFileName(root).StartsWith(Prefix, StringComparison.Ordinal)
                    || !File.Exists(markerPath)
                    || !string.Equals(File.ReadAllText(markerPath), _marker, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException($"Refusing to clean unowned test directory '{root}'.");
                }

                Directory.Delete(root, recursive: true);
            }
        }

        private class MinimalTestPipeline : ITrainingPipeline
        {
            private readonly MlOptions _options;
            public MinimalTestPipeline(MlOptions options) { _options = options; }
            public string ModelName => "unit_test_minimal";
            public MlTaskType TaskType => MlTaskType.Regression;
            public string AlgorithmName => "UnitTestAlgo";
            public string FeatureColumnName => "Features";
            public Type InputType => typeof(TestRow);
            public string LabelColumnName => "Label";
            public string? ChronologicalSortColumnName => "DateCreation";
            public string ModelFileName => "unit_test_minimal.zip";

            public IEstimator<ITransformer> BuildPipeline(MLContext mlContext)
            {
                // Minimal pipeline: map label and use a trivial trainer (we won't actually train complex models)
                var pipeline = mlContext.Transforms.Concatenate("Features", nameof(TestRow.FeatureValue))
                    .Append(mlContext.Regression.Trainers.Ols(labelColumnName: "Label"));
                return pipeline;
            }

            public System.Collections.Generic.IEnumerable<object> GenerateMinimalTrainingRows()
            {
                // Produce a deterministic set of rows sufficient for minimal training checks (e.g., 120 rows)
                var list = new System.Collections.Generic.List<object>();
                var now = DateTime.UtcNow;
                for (int i = 0; i < 200; i++)
                {
                    var feature = (float)(i + 1);
                    // Make Label a linear function of FeatureValue so the trainer can fit well and pass quality gates
                    list.Add(new TestRow { Label = feature * 0.5f + 1.0f, DateCreation = now.AddMinutes(-i), TicketId = i + 1, FeatureValue = feature });
                }
                return list;
            }

            public object GetPrediction(object input) => throw new NotImplementedException();
        }

        private class TestRow
        {
            public float Label { get; set; }
            public DateTime DateCreation { get; set; }
            public int TicketId { get; set; }
            public float FeatureValue { get; set; }
        }
    }
}
