using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.ML;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Provenance;
using SmartTickets.ML.Training.Trainers;
using SmartTickets.ML.Caching;
using SmartTickets.ML.Training.Pipelines;
using SmartTickets.ML.Training.Evaluation;
using SmartTickets.ML.Training.Quality;
using SmartTickets.ML.Exceptions;
using Moq;
using Xunit;

namespace SmartTickets.Tests.ML
{
    public class TrainerServiceFailClosedTests
    {
        [Fact]
        public async Task TrainAsync_When_MetadataGeneratorThrows_DoesNotPublishCandidateArtifact()
        {
            var temp = Path.Combine(Path.GetTempPath(), "trainer_failclosed_test" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);

            var mlContext = new MLContext(seed: 42);
            var options = Options.Create(new MlOptions
            {
                ModelsBasePath = temp,
                ReportsPath = temp,
                ValidationFraction = 0.10,
                FinalTestFraction = 0.10,
                MinTrainingSamples = 10,
                RandomSeed = 42
            });

            var inMemoryProvider = new InMemoryModelProvider();
            // Faulty generator that always throws to simulate generation failure
            var faultyGenerator = new FaultyMetadataGenerator();

            var trainer = new TrainerService(mlContext, inMemoryProvider, Options.Create(options.Value), NullLogger<TrainerService>.Instance, new DummyCalibrationMonitor(), Mock.Of<IModelGenerationRuntime>(), null, faultyGenerator);

            var pipeline = new MinimalTestPipeline(options.Value);
            var rows = pipeline.GenerateMinimalTrainingRows().Cast<TestRow>();
            var dataView = mlContext.Data.LoadFromEnumerable(rows);

            // Act
            var ex = await Assert.ThrowsAsync<MlTrainingException>(async () => await trainer.TrainAsync(pipeline, dataView, CancellationToken.None));

            // A failed candidate must not publish a partial artifact.
            var modelPath = Path.Combine(temp, "unit_test_faulty", "model.zip");
            var metadataPath = Path.Combine(temp, "unit_test_faulty", "metadata.json");
            Assert.False(File.Exists(modelPath));
            Assert.False(File.Exists(metadataPath));

            // Cleanup
            try { Directory.Delete(temp, recursive: true); } catch { }
        }

        [Fact]
        public async Task TrainAsync_When_DatasetQualityThrows_DoesNotPublishCandidateArtifact()
        {
            var temp = Path.Combine(Path.GetTempPath(), "trainer_quality_failclosed_test" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);

            try
            {
                var mlContext = new MLContext(seed: 42);
                var options = Options.Create(new MlOptions
                {
                    ModelsBasePath = temp,
                    ReportsPath = temp,
                    MinTrainingSamples = 10,
                    RandomSeed = 42
                });
                var provider = new InMemoryModelProvider();
                var trainer = new TrainerService(
                    mlContext,
                    provider,
                    options,
                    NullLogger<TrainerService>.Instance,
                    new DummyCalibrationMonitor(),
                    Mock.Of<IModelGenerationRuntime>(),
                    new ThrowingDatasetQualityService());
                var pipeline = new MinimalTestPipeline(options.Value);
                var dataView = mlContext.Data.LoadFromEnumerable(pipeline.GenerateMinimalTrainingRows().Cast<TestRow>());

                await Assert.ThrowsAsync<MlTrainingException>(() =>
                    trainer.TrainAsync(pipeline, dataView, CancellationToken.None));

                Assert.False(File.Exists(Path.Combine(temp, "unit_test_faulty", "model.zip")));
                Assert.False(File.Exists(Path.Combine(temp, "unit_test_faulty", "metadata.json")));
            }
            finally
            {
                try { Directory.Delete(temp, recursive: true); } catch { }
            }
        }

        [Fact]
        public async Task TrainAsync_When_DatasetQualityBlocks_DoesNotPublishOrReload()
            {
                var temp = Path.Combine(Path.GetTempPath(), "trainer_quality_blocked_test" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(temp);

                try
                {
                    var mlContext = new MLContext(seed: 42);
                    var options = Options.Create(new MlOptions
                    {
                        ModelsBasePath = temp,
                        ReportsPath = temp,
                        MinTrainingSamples = 10,
                        RandomSeed = 42
                    });
                    var provider = new CountingModelProvider();
                    var trainer = new TrainerService(
                        mlContext,
                        provider,
                        options,
                        NullLogger<TrainerService>.Instance,
                        new DummyCalibrationMonitor(),
                        Mock.Of<IModelGenerationRuntime>(),
                        new BlockingDatasetQualityService());
                    var pipeline = new MinimalTestPipeline(options.Value);
                    var dataView = mlContext.Data.LoadFromEnumerable(pipeline.GenerateMinimalTrainingRows().Cast<TestRow>());

                    await Assert.ThrowsAsync<MlTrainingException>(() =>
                        trainer.TrainAsync(pipeline, dataView, CancellationToken.None));

                    Assert.Equal(0, provider.ReloadCount);
                    Assert.False(File.Exists(Path.Combine(temp, "unit_test_faulty", "model.zip")));
                    Assert.False(File.Exists(Path.Combine(temp, "unit_test_faulty", "metadata.json")));
                }
                finally
                {
                    try { Directory.Delete(temp, recursive: true); } catch { }
                }
            }

            [Fact]
            public async Task TrainAsync_When_DatasetQualityReturnsNull_DoesNotPublishOrReload()
            {
                var temp = Path.Combine(Path.GetTempPath(), "trainer_quality_null_test" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(temp);

                try
                {
                    var mlContext = new MLContext(seed: 42);
                    var options = Options.Create(new MlOptions
                    {
                        ModelsBasePath = temp,
                        ReportsPath = temp,
                        MinTrainingSamples = 10,
                        RandomSeed = 42
                    });
                    var provider = new CountingModelProvider();
                    var trainer = new TrainerService(
                        mlContext,
                        provider,
                        options,
                        NullLogger<TrainerService>.Instance,
                        new DummyCalibrationMonitor(),
                        Mock.Of<IModelGenerationRuntime>(),
                        new NullDatasetQualityService());
                    var pipeline = new MinimalTestPipeline(options.Value);
                    var dataView = mlContext.Data.LoadFromEnumerable(pipeline.GenerateMinimalTrainingRows().Cast<TestRow>());

                    await Assert.ThrowsAsync<MlTrainingException>(() =>
                        trainer.TrainAsync(pipeline, dataView, CancellationToken.None));

                    Assert.Equal(0, provider.ReloadCount);
                    Assert.False(File.Exists(Path.Combine(temp, "unit_test_faulty", "model.zip")));
                }
                finally
                {
                    try { Directory.Delete(temp, recursive: true); } catch { }
                }
            }

        private class FaultyMetadataGenerator : IMetadataGenerator
        {
            public Task<(string RawMetadataFileSha256, string CanonicalMetadataSha256, string RecordedMetadataSha256)> GenerateAndPersistMetadataAsync(object metadataObject, string path)
            {
                throw new MlTrainingException("unit_test_faulty", "Injected metadata generator failure for testing.");
            }
        }

        private class InMemoryModelProvider : IModelProvider
        {
            public Task<ITransformer> GetModelAsync(string modelName) => Task.FromException<ITransformer>(new NotImplementedException());
            public virtual Task ReloadModelAsync(string modelName) => Task.CompletedTask;
            public bool IsModelAvailable(string modelName) => false;
            public ModelMetadata? GetMetadata(string modelName) => null;
            public void RecordInference(string modelName, bool fromCache, double durationMs) { }
        }

        private class DummyCalibrationMonitor : ICalibrationMonitor
        {
            public void EvaluateCalibration(ModelMetadata? existingMetadata, ModelMetadata newMetadata) { }
        }

        private sealed class ThrowingDatasetQualityService : IDatasetQualityService
        {
            public Task<DatasetQualityReport> AnalyzeAsync(
                IDataView dataView,
                string modelName,
                Type inputType,
                string? labelColumnName = null,
                CancellationToken cancellationToken = default)
                => throw new InvalidOperationException("Injected dataset quality failure.");
        }

        private sealed class BlockingDatasetQualityService : IDatasetQualityService
        {
            public Task<DatasetQualityReport> AnalyzeAsync(
                IDataView dataView,
                string modelName,
                Type inputType,
                string? labelColumnName = null,
                CancellationToken cancellationToken = default)
                => Task.FromResult(new DatasetQualityReport
                {
                    ModelName = modelName,
                    BlockingIssues = new List<string> { "Injected blocking quality issue." }
                });
        }

        private sealed class NullDatasetQualityService : IDatasetQualityService
        {
            public Task<DatasetQualityReport> AnalyzeAsync(
                IDataView dataView,
                string modelName,
                Type inputType,
                string? labelColumnName = null,
                CancellationToken cancellationToken = default)
                => Task.FromResult<DatasetQualityReport>(null!);
        }

        private sealed class CountingModelProvider : InMemoryModelProvider
        {
            public int ReloadCount { get; private set; }

            public override Task ReloadModelAsync(string modelName)
            {
                ReloadCount++;
                return Task.CompletedTask;
            }
        }

        private class MinimalTestPipeline : ITrainingPipeline
        {
            private readonly MlOptions _options;
            public MinimalTestPipeline(MlOptions options) { _options = options; }
            public string ModelName => "unit_test_faulty";
            public MlTaskType TaskType => MlTaskType.Regression;
            public string AlgorithmName => "UnitTestAlgo";
            public string FeatureColumnName => "Features";
            public Type InputType => typeof(TestRow);
            public string LabelColumnName => "Label";
            public string? ChronologicalSortColumnName => "DateCreation";
            public string ModelFileName => "unit_test_faulty.zip";

            public IEstimator<ITransformer> BuildPipeline(MLContext mlContext)
            {
                var pipeline = mlContext.Transforms.Concatenate("Features", nameof(TestRow.FeatureValue))
                    .Append(mlContext.Regression.Trainers.Ols(labelColumnName: "Label"));
                return pipeline;
            }

            public System.Collections.Generic.IEnumerable<object> GenerateMinimalTrainingRows()
            {
                var list = new System.Collections.Generic.List<object>();
                var now = DateTime.UtcNow;
                for (int i = 0; i < 50; i++)
                {
                    var feature = (float)(i + 1);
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
