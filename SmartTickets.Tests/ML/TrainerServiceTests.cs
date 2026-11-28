using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.ML;
using Moq;
using SmartTickets.ML.Caching;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Data.Models;
using SmartTickets.ML.Exceptions;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Training.Evaluation;
using SmartTickets.ML.Training.Trainers;
using SmartTickets.ML.Training.Pipelines;
using SmartTickets.ML.Training.Quality;
using SmartTickets.ML.Utilities;
using Xunit;

namespace SmartTickets.Tests.ML;

public class TrainerServiceTests
{
    private readonly MLContext _mlContext;
    private readonly Mock<IModelProvider> _modelProviderMock;
    private readonly Mock<IModelGenerationRuntime> _modelGenerationRuntimeMock;
    private readonly Mock<ICalibrationMonitor> _calibrationMonitorMock;
    private readonly Mock<ITrainingPipeline> _pipelineMock;

    public TrainerServiceTests()
    {
        _mlContext = new MLContext(seed: 42);
        _modelProviderMock = new Mock<IModelProvider>();
        _modelGenerationRuntimeMock = new Mock<IModelGenerationRuntime>();
        _calibrationMonitorMock = new Mock<ICalibrationMonitor>();
        _pipelineMock = new Mock<ITrainingPipeline>();

        _pipelineMock.Setup(p => p.ModelName).Returns("TestModel");
        _pipelineMock.Setup(p => p.ModelFileName).Returns("test_model.zip");
        _pipelineMock.Setup(p => p.TaskType).Returns(MlTaskType.Regression);
        _pipelineMock.Setup(p => p.AlgorithmName).Returns("TestAlgo");
        _modelGenerationRuntimeMock
            .Setup(runtime => runtime.AcquireModelUpdateLockAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new NoopDisposable());
        _modelGenerationRuntimeMock
            .Setup(runtime => runtime.PrepareCandidateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((string modelName, string _, CancellationToken _) => new PreparedCandidate(modelName));
    }

    [Fact]
    public async Task TrainAsync_WithInsufficientData_ThrowsMlTrainingException()
    {
        // Arrange
        var options = Options.Create(new MlOptions { MinTrainingSamples = 100 });
        var service = new TrainerService(_mlContext, _modelProviderMock.Object, options, NullLogger<TrainerService>.Instance, _calibrationMonitorMock.Object, _modelGenerationRuntimeMock.Object);

        // Creer un petit jeu de donnees (10 lignes < 100)
        var data = new List<SatisfactionData>();
        for (int i = 0; i < 10; i++) data.Add(new SatisfactionData());
        var dataView = _mlContext.Data.LoadFromEnumerable(data);

        // Act & Assert
        var ex = await Assert.ThrowsAsync<MlTrainingException>(() => service.TrainAsync(_pipelineMock.Object, dataView));
        Assert.Contains("Dataset insuffisant", ex.Message);
    }

    [Fact]
    public async Task TrainAsync_Success_WritesZipAndMetadata_AndActivatesGeneration()
    {
        // Arrange
        var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(tempDir);

        try
        {
            var options = Options.Create(new MlOptions
            {
                ModelsBasePath = tempDir,
                ReportsPath = tempDir,
                MinTrainingSamples = 10,
                MinimumAcceptableRSquared = -1.0
            });
            var service = new TrainerService(
                _mlContext,
                _modelProviderMock.Object,
                options,
                NullLogger<TrainerService>.Instance,
                _calibrationMonitorMock.Object,
                _modelGenerationRuntimeMock.Object);

            // Mock pipeline pour retourner un estimateur bidon mais valide
            var pipeline = new SatisfactionPipeline(options);

            var data = new List<SatisfactionData>();
            for (int i = 0; i < 20; i++) // 20 > 10 (MinTrainingSamples)
            {
                data.Add(new SatisfactionData
                {
                    TicketId = i + 1,
                    DateCreation = DateTime.UtcNow.AddDays(i),
                    Priorite = i % 3,
                    SecteurEntreprise = "IT",
                    DureeEstimeeMinutes = i * 10 + 10,
                    Note = (i % 5) + 1
                });
            }
            var dataView = _mlContext.Data.LoadFromEnumerable(data);

            _modelProviderMock.Setup(m => m.GetMetadata("Satisfaction")).Returns(new ModelMetadata { Version = 1 });

            // Act
            var result = await service.TrainAsync(pipeline, dataView);
            var secondResult = await service.TrainAsync(pipeline, dataView);

            // Assert
            Assert.NotNull(result);
            Assert.Equal("Satisfaction", result.ModelName);

            // Verifier que le fichier zip existe
            var modelPath = Path.Combine(tempDir, "satisfaction", "model.zip");
            Assert.True(File.Exists(modelPath));

            // Verifier que le metadata existe
            var metadataPath = Path.Combine(tempDir, "satisfaction", "metadata.json");
            Assert.True(File.Exists(metadataPath));

            // Verifier que l'on peut deserialiser le metadata
            var metadataJson = await File.ReadAllTextAsync(metadataPath);
            var metadata = JsonSerializer.Deserialize<ModelMetadata>(metadataJson);
            Assert.NotNull(metadata);
            Assert.Equal(2, metadata.Version); // Version a du etre incrementee (1 -> 2)
            Assert.Equal(FeatureSchemaVersioning.GetVersion(typeof(SatisfactionData)), metadata.FeatureSchemaVersion);
            Assert.Equal("PASSED", metadata.ModelQualityGateStatus);
            Assert.Equal("CHAMPION", metadata.ChampionStatus);
            Assert.Equal("NOT_REQUESTED", metadata.ProductionPromotionStatus);
            Assert.Equal("VALIDATION_ONLY", metadata.CertificationStatus);
            Assert.True(metadata.Decision?.Accepted);

            var historyPath = Path.Combine(tempDir, "history.jsonl");
            Assert.True(File.Exists(historyPath));
            var historyEntries = await File.ReadAllLinesAsync(historyPath);
            Assert.Equal(2, CountHistoryEvents(historyEntries, "attempt_started"));
            Assert.Equal(2, CountHistoryEvents(historyEntries, "activated"));
            Assert.Equal("Satisfaction", secondResult.ModelName);
            Assert.Equal(2, GetRunIdsForEvent(historyEntries, "attempt_started")
                .Count(runId => File.Exists(Path.Combine(
                    tempDir,
                    "attempts",
                    "Satisfaction",
                    runId,
                    "attempt.json"))));

            _modelGenerationRuntimeMock.Verify(
                runtime => runtime.ActivateCandidate(It.Is<IPreparedModelGeneration>(candidate => candidate.ModelName == "Satisfaction")),
                Times.Exactly(2));
        }

        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public async Task TrainAsync_FailedAttemptIsRecordedWithoutPublicationOrActivation()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var options = Options.Create(new MlOptions
            {
                ModelsBasePath = tempDir,
                ReportsPath = tempDir,
                MinTrainingSamples = 10
            });
            var service = new TrainerService(
                _mlContext,
                _modelProviderMock.Object,
                options,
                NullLogger<TrainerService>.Instance,
                _calibrationMonitorMock.Object,
                _modelGenerationRuntimeMock.Object);
            var pipeline = new Mock<ITrainingPipeline>();
            pipeline.SetupGet(item => item.ModelName).Returns("Satisfaction");
            pipeline.SetupGet(item => item.ModelFileName).Returns("model.zip");
            pipeline.SetupGet(item => item.TaskType).Returns(MlTaskType.Regression);
            pipeline.SetupGet(item => item.AlgorithmName).Returns("test");
            pipeline.SetupGet(item => item.InputType).Returns(typeof(SatisfactionData));
            pipeline.SetupGet(item => item.LabelColumnName).Returns("Label");
            pipeline.SetupGet(item => item.ChronologicalSortColumnName).Returns(nameof(SatisfactionData.DateCreation));
            pipeline.Setup(item => item.BuildPipeline(It.IsAny<MLContext>()))
                .Throws(new InvalidOperationException("synthetic pipeline failure"));
            var data = _mlContext.Data.LoadFromEnumerable(
                Enumerable.Range(0, 20).Select(index => new SatisfactionData
                {
                    TicketId = index + 1,
                    DateCreation = DateTime.UtcNow.AddMinutes(index),
                    Note = index % 5 + 1
                }));

            await Assert.ThrowsAsync<MlTrainingException>(
                () => service.TrainAsync(pipeline.Object, data));

            var historyEntries = await File.ReadAllLinesAsync(Path.Combine(tempDir, "history.jsonl"));
            Assert.Equal(1, CountHistoryEvents(historyEntries, "attempt_started"));
            Assert.Equal(1, CountHistoryEvents(historyEntries, "failed"));
            Assert.Equal(0, CountHistoryEvents(historyEntries, "published"));
            Assert.Equal(0, CountHistoryEvents(historyEntries, "activated"));
            _modelGenerationRuntimeMock.Verify(
                runtime => runtime.ActivateCandidate(It.IsAny<IPreparedModelGeneration>()),
                Times.Never);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task TrainAsync_ConcurrentAcceptedAndRejectedAttempts_CompareUnderPromotionLockAndPreserveHistory()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        using var promotionLock = new SemaphoreSlim(1, 1);
        var runtime = new Mock<IModelGenerationRuntime>();
        var activeMetadataLock = new object();
        var currentAttempt = new AsyncLocal<string?>();
        var goodAttemptHasLock = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var badAttemptIsWaiting = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        ModelMetadata? activeMetadata = null;
        var lockHeld = 0;

        runtime.Setup(mock => mock.AcquireModelUpdateLockAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .Returns(async (string _, CancellationToken token) =>
            {
                if (currentAttempt.Value == "good")
                {
                    await promotionLock.WaitAsync(token);
                    Volatile.Write(ref lockHeld, 1);
                    goodAttemptHasLock.TrySetResult(true);
                    await badAttemptIsWaiting.Task.WaitAsync(token);
                }
                else
                {
                    badAttemptIsWaiting.TrySetResult(true);
                    await goodAttemptHasLock.Task.WaitAsync(token);
                    await promotionLock.WaitAsync(token);
                    Volatile.Write(ref lockHeld, 1);
                }

                return new CallbackDisposable(() =>
                {
                    Volatile.Write(ref lockHeld, 0);
                    promotionLock.Release();
                });
            });
        runtime.Setup(mock => mock.PrepareCandidateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((string modelName, string _, CancellationToken _) => new PreparedCandidate(modelName));
        runtime.Setup(mock => mock.ActivateCandidate(It.IsAny<IPreparedModelGeneration>()))
            .Callback(() =>
            {
                var metadataPath = Path.Combine(tempDir, "satisfaction", "metadata.json");
                var metadata = JsonSerializer.Deserialize<ModelMetadata>(
                    File.ReadAllText(metadataPath),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                Assert.NotNull(metadata?.Report?.RegressionMetrics);
                // Model a stronger active champion so the queued challenger is deterministically rejected.
                var championReport = metadata!.Report! with
                {
                    RegressionMetrics = metadata.Report.RegressionMetrics! with
                    {
                        RSquared = 1.0
                    }
                };
                lock (activeMetadataLock)
                {
                    activeMetadata = metadata with { Report = championReport };
                }
            });
        _modelProviderMock.Setup(mock => mock.GetMetadata("Satisfaction"))
            .Returns(() =>
            {
                Assert.Equal(1, Volatile.Read(ref lockHeld));
                lock (activeMetadataLock)
                {
                    return activeMetadata;
                }
            });

        try
        {
            var options = Options.Create(new MlOptions
            {
                ModelsBasePath = tempDir,
                ReportsPath = tempDir,
                MinTrainingSamples = 10,
                MinimumImprovementThreshold = 0.01,
                MinimumAcceptableRSquared = -1.0
            });
            var service = new TrainerService(
                _mlContext,
                _modelProviderMock.Object,
                options,
                NullLogger<TrainerService>.Instance,
                _calibrationMonitorMock.Object,
                runtime.Object);
            var pipeline = new SatisfactionPipeline(options);
            var goodData = Enumerable.Range(0, 20).Select(index => new SatisfactionData
            {
                TicketId = index + 1,
                DateCreation = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                Priorite = 1,
                SecteurEntreprise = "IT",
                DureeEstimeeMinutes = 30,
                Note = index % 2 == 0 ? 2 : 4
            }).ToList();
            var badData = goodData.Select((row, index) => new SatisfactionData
            {
                TicketId = row.TicketId,
                DateCreation = row.DateCreation,
                Priorite = row.Priorite,
                SecteurEntreprise = row.SecteurEntreprise,
                DureeEstimeeMinutes = row.DureeEstimeeMinutes,
                Note = index % 2 == 0 ? 1 : 5
            }).ToList();
            var goodDataView = _mlContext.Data.LoadFromEnumerable(goodData);
            var badDataView = _mlContext.Data.LoadFromEnumerable(badData);

            await Task.WhenAll(
                Task.Run(async () =>
                {
                    currentAttempt.Value = "good";
                    await service.TrainAsync(pipeline, goodDataView);
                }),
                Task.Run(async () =>
                {
                    currentAttempt.Value = "bad";
                    await service.TrainAsync(pipeline, badDataView);
                }));

            var historyPath = Path.Combine(tempDir, "history.jsonl");
            var historyEntries = await File.ReadAllLinesAsync(historyPath);
            Assert.Equal(2, CountHistoryEvents(historyEntries, "attempt_started"));
            Assert.Equal(1, CountHistoryEvents(historyEntries, "activated"));
            Assert.Equal(1, CountHistoryEvents(historyEntries, "rejected"));
            Assert.Equal(1, CountHistoryEvents(historyEntries, "candidate_prepared"));
            var attemptStatuses = GetRunIdsForEvent(historyEntries, "attempt_started")
                .Select(runId =>
                {
                    var attemptPath = Path.Combine(
                        tempDir,
                        "attempts",
                        "Satisfaction",
                        runId,
                        "attempt.json");
                    using var document = JsonDocument.Parse(File.ReadAllText(attemptPath));
                    return document.RootElement.GetProperty("status").GetString();
                })
                .ToArray();
            Assert.Contains("REJECTED", attemptStatuses);
            Assert.Contains("PUBLISHED_AND_ACTIVATED", attemptStatuses);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task TrainAsync_WithMinimalImprovementThreshold_DoesNotSaveChampion()
    {
        // Arrange
        var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(tempDir);

        try
        {
            var options = Options.Create(new MlOptions
            {
                ModelsBasePath = tempDir,
                ReportsPath = tempDir,
                MinTrainingSamples = 10,
                MinimumImprovementThreshold = 1000.0,
                MinimumAcceptableRSquared = -1.0
            });
            var service = new TrainerService(_mlContext, _modelProviderMock.Object, options, NullLogger<TrainerService>.Instance, _calibrationMonitorMock.Object, _modelGenerationRuntimeMock.Object);

            var pipeline = new SatisfactionPipeline(options);

            var data = new List<SatisfactionData>();
            for (int i = 0; i < 20; i++)
            {
                data.Add(new SatisfactionData
                {
                    TicketId = i + 1,
                    DateCreation = DateTime.UtcNow.AddDays(i),
                    Priorite = i % 3,
                    SecteurEntreprise = "IT",
                    DureeEstimeeMinutes = i * 10 + 10,
                    Note = (i % 5) + 1
                });
            }
            var dataView = _mlContext.Data.LoadFromEnumerable(data);

            _modelProviderMock.Setup(m => m.GetMetadata("Satisfaction")).Returns(new ModelMetadata
            {
                Version = 1,
                Report = new TrainingReport
                {
                    RegressionMetrics = new RegressionMetricsReport
                    {
                        RootMeanSquaredError = 1.0,
                        MeanAbsoluteError = 1.0,
                        RSquared = 0.0
                    }
                }
            });

            // Act
            var result = await service.TrainAsync(pipeline, dataView);

            // Assert
            Assert.NotNull(result);
            Assert.Equal("Satisfaction", result.ModelName);
            var modelPath = Path.Combine(tempDir, "satisfaction", "model.zip");
            Assert.False(File.Exists(modelPath));
            var metadataPath = Path.Combine(tempDir, "satisfaction", "metadata.json");
            Assert.False(File.Exists(metadataPath));
            _modelProviderMock.Verify(m => m.ReloadModelAsync("Satisfaction"), Times.Never);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void IsModelBetter_RequiresF1AndRecallImprovements_ForBinaryClassification()
    {
        var options = Options.Create(new MlOptions
        {
            MinimumImprovementThreshold = 0.01,
            MinimumClassificationF1Threshold = 0.02,
            MinimumClassificationRecallThreshold = 0.03
        });
        var service = new TrainerService(_mlContext, _modelProviderMock.Object, options, NullLogger<TrainerService>.Instance, _calibrationMonitorMock.Object, _modelGenerationRuntimeMock.Object);

        var challenger = new ModelEvaluationResult
        {
            TaskType = MlTaskType.BinaryClassification,
            Auc = 0.86,
            F1Score = 0.75,
            PositiveRecall = 0.73,
            BrierScore = 0.12
        };
        var champion = new TrainingReport
        {
            BinaryMetrics = new BinaryMetricsReport
            {
                AreaUnderRocCurve = 0.84,
                F1Score = 0.72,
                PositiveRecall = 0.69,
                BrierScore = 0.15
            }
        };

        var method = typeof(TrainerService).GetMethod("IsModelBetter", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);

        var isBetter = (bool)method!.Invoke(service, [challenger, champion])!;

        Assert.True(isBetter);
    }

    [Fact]
    public void AbsoluteQualityGate_RejectsNonFiniteRegressionMetrics()
    {
        var service = new TrainerService(
            _mlContext,
            _modelProviderMock.Object,
            Options.Create(new MlOptions()),
            NullLogger<TrainerService>.Instance,
            _calibrationMonitorMock.Object,
            _modelGenerationRuntimeMock.Object);

        var method = typeof(TrainerService).GetMethod(
            "PassesAbsoluteQualityGate",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);

        var result = new ModelEvaluationResult
        {
            TaskType = MlTaskType.Regression,
            Rms = double.NaN,
            Mae = 10,
            Rsquared = 0.5
        };

        var passes = (bool)method!.Invoke(service, [result])!;

        Assert.False(passes);
    }

    [Fact]
    public void IsModelAvailable_RejectsArtifactWithoutCertifiedMetadata()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var satisfactionDir = Path.Combine(tempDir, "satisfaction");
            var slaRiskDir = Path.Combine(tempDir, "slarisk");
            Directory.CreateDirectory(satisfactionDir);
            Directory.CreateDirectory(slaRiskDir);

            File.WriteAllText(Path.Combine(satisfactionDir, "model.zip"), "legacy-satisfaction-model");
            File.WriteAllText(Path.Combine(slaRiskDir, "model.zip"), "legacy-slarisk-model");

            var options = Options.Create(new MlOptions
            {
                ModelsBasePath = tempDir,
                Satisfaction = new ModelConfig { ModelFileName = "model.zip" },
                SlaRisk = new ModelConfig { ModelFileName = "model.zip" }
            });

            var provider = new ModelProvider(_mlContext, options, NullLogger<ModelProvider>.Instance);

            Assert.False(provider.IsModelAvailable("Satisfaction"));
            Assert.False(provider.IsModelAvailable("SlaRisk"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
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

    private sealed class CallbackDisposable(Action dispose) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                dispose();
        }
    }

    private static int CountHistoryEvents(IEnumerable<string> lines, string eventName)
    {
        return lines.Count(line =>
        {
            using var document = JsonDocument.Parse(line);
            return document.RootElement.GetProperty("eventName").GetString() == eventName;
        });
    }

    private static List<string> GetRunIdsForEvent(IEnumerable<string> lines, string eventName)
    {
        var runIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (root.GetProperty("eventName").GetString() == eventName)
                runIds.Add(root.GetProperty("runId").GetString()!);
        }

        return runIds.ToList();
    }
}
