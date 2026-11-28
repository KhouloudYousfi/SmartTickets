using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.ML;
using Moq;
using Xunit;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Training.Trainers;
using SmartTickets.ML.Training.Pipelines;
using SmartTickets.ML.Data.Models;
using SmartTickets.ML.Training.Evaluation;
using SmartTickets.ML.Training.Quality;
using SmartTickets.ML.Training;

namespace SmartTickets.Tests.ML
{
    public class TrainerServiceSplitDeterminismTests
    {
        private sealed class DummyModelProvider : SmartTickets.ML.Interfaces.IModelProvider
        {
            public System.Threading.Tasks.Task<Microsoft.ML.ITransformer> GetModelAsync(string modelName) => System.Threading.Tasks.Task.FromResult<Microsoft.ML.ITransformer>(null!);
            public System.Threading.Tasks.Task ReloadModelAsync(string modelName) => System.Threading.Tasks.Task.CompletedTask;
            public bool IsModelAvailable(string modelName) => false;
            public ModelMetadata? GetMetadata(string modelName) => null;
            public void RecordInference(string modelName, bool fromCache, double durationMs) { }
        }

        [Fact]
        public void ChronologicalSplit_UsesDateCreationThenTicketId_RegardlessOfEnumerationOrder()
        {
            var mlContext = new MLContext(seed: 0);

            var asOf = new DateTime(2026, 8, 21, 12, 0, 0, DateTimeKind.Utc);
            var listA = new List<SatisfactionData>
            {
                new SatisfactionData { TicketId = 20, DateCreation = asOf },
                new SatisfactionData { TicketId = 10, DateCreation = asOf },
                new SatisfactionData { TicketId = 30, DateCreation = asOf }
            };

            var listB = new List<SatisfactionData>
            {
                new SatisfactionData { TicketId = 10, DateCreation = asOf },
                new SatisfactionData { TicketId = 30, DateCreation = asOf },
                new SatisfactionData { TicketId = 20, DateCreation = asOf }
            };

            var dataViewA = mlContext.Data.LoadFromEnumerable(listA);
            var dataViewB = mlContext.Data.LoadFromEnumerable(listB);

            var trainer = new TrainerService(
                mlContext,
                new DummyModelProvider(),
                Options.Create(new MlOptions()),
                NullLogger<TrainerService>.Instance,
                new CalibrationMonitor(NullLogger<CalibrationMonitor>.Instance),
                Mock.Of<SmartTickets.ML.Interfaces.IModelGenerationRuntime>(),
                null);

            var pipeline = new SatisfactionPipeline(Options.Create(new MlOptions()));
            var method = typeof(TrainerService).GetMethod("ChronologicalTrainValidationFinalTestSplit", BindingFlags.NonPublic | BindingFlags.Instance)!;

            var resultA = method.Invoke(trainer, new object[] { dataViewA, pipeline, 0.10d, 0.10d });
            var tupleA = Assert.IsType<ValueTuple<Microsoft.ML.IDataView, Microsoft.ML.IDataView, Microsoft.ML.IDataView>>(resultA);
            var trainIdsA = mlContext.Data.CreateEnumerable<SatisfactionData>(tupleA.Item1, reuseRowObject: false).Select(r => r.TicketId).ToList();
            var validationIdsA = mlContext.Data.CreateEnumerable<SatisfactionData>(tupleA.Item2, reuseRowObject: false).Select(r => r.TicketId).ToList();
            var finalTestIdsA = mlContext.Data.CreateEnumerable<SatisfactionData>(tupleA.Item3, reuseRowObject: false).Select(r => r.TicketId).ToList();

            var resultB = method.Invoke(trainer, new object[] { dataViewB, pipeline, 0.10d, 0.10d });
            var tupleB = Assert.IsType<ValueTuple<Microsoft.ML.IDataView, Microsoft.ML.IDataView, Microsoft.ML.IDataView>>(resultB);
            var trainIdsB = mlContext.Data.CreateEnumerable<SatisfactionData>(tupleB.Item1, reuseRowObject: false).Select(r => r.TicketId).ToList();
            var validationIdsB = mlContext.Data.CreateEnumerable<SatisfactionData>(tupleB.Item2, reuseRowObject: false).Select(r => r.TicketId).ToList();
            var finalTestIdsB = mlContext.Data.CreateEnumerable<SatisfactionData>(tupleB.Item3, reuseRowObject: false).Select(r => r.TicketId).ToList();

            Assert.Equal(new List<int>(), validationIdsA);
            Assert.Equal(new List<int>(), finalTestIdsA);
            Assert.Equal(new List<int> { 10, 20, 30 }, trainIdsA);

            Assert.Equal(trainIdsA, trainIdsB);
            Assert.Equal(validationIdsA, validationIdsB);
            Assert.Equal(finalTestIdsA, finalTestIdsB);
        }

        [Fact]
        public void ChronologicalSplit_ExactCurrentDatasetBoundaryCounts_Are_4784_598_598()
        {
            var rows = Enumerable.Range(1, 5980)
                .Select(i => new SatisfactionData
                {
                    TicketId = i,
                    DateCreation = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(i)
                })
                .ToList();

            var split = TrainingSplitHelper.ComputeChronologicalThreeWaySplit(rows, 0.10d, 0.10d);

            Assert.Equal(4784, split.Train.Count);
            Assert.Equal(598, split.Validation.Count);
            Assert.Equal(598, split.FinalTest.Count);
            Assert.Equal(5980, split.Train.Count + split.Validation.Count + split.FinalTest.Count);
        }

        [Fact]
        public void ChronologicalSplit_RejectsMissingDateCreation()
        {
            var rows = new List<MissingDateCreationRow>
            {
                new MissingDateCreationRow { TicketId = 1, Label = "x" }
            };

            var ex = Assert.Throws<InvalidOperationException>(() =>
                TrainingSplitHelper.ComputeChronologicalThreeWaySplit(rows, 0.10d, 0.10d));

            Assert.Contains("DateCreation", ex.Message, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void ChronologicalSplit_RejectsMissingTicketId()
        {
            var rows = new List<MissingTicketIdRow>
            {
                new MissingTicketIdRow { DateCreation = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) }
            };

            var ex = Assert.Throws<InvalidOperationException>(() =>
                TrainingSplitHelper.ComputeChronologicalThreeWaySplit(rows, 0.10d, 0.10d));

            Assert.Contains("TicketId", ex.Message, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void ChronologicalSplit_UsesHashSeparation_AndExactUnionCoverage()
        {
            var rows = Enumerable.Range(1, 12)
                .Select(i => new SatisfactionData
                {
                    TicketId = i,
                    DateCreation = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(i)
                })
                .ToList();

            var split = TrainingSplitHelper.ComputeChronologicalThreeWaySplit(rows, 0.10d, 0.10d);
            var trainIds = split.Train.Select(r => r.TicketId).ToHashSet();
            var validationIds = split.Validation.Select(r => r.TicketId).ToHashSet();
            var finalIds = split.FinalTest.Select(r => r.TicketId).ToHashSet();

            Assert.Empty(trainIds.Intersect(validationIds));
            Assert.Empty(trainIds.Intersect(finalIds));
            Assert.Empty(validationIds.Intersect(finalIds));
            Assert.Equal(
                rows.Select(r => r.TicketId).OrderBy(id => id),
                trainIds.Union(validationIds).Union(finalIds).OrderBy(id => id));
            Assert.NotEqual(ComputeHash(trainIds), ComputeHash(validationIds));
            Assert.NotEqual(ComputeHash(trainIds), ComputeHash(finalIds));
            Assert.NotEqual(ComputeHash(validationIds), ComputeHash(finalIds));
        }

        [Fact]
        public void ChronologicalSplit_RequiresDateCreationAndTicketIdOrdering()
        {
            var rows = new List<NoOrderingRow>
            {
                new NoOrderingRow { TicketId = 1, Value = 10 },
                new NoOrderingRow { TicketId = 2, Value = 20 },
                new NoOrderingRow { TicketId = 3, Value = 30 }
            };

            var ex = Assert.Throws<InvalidOperationException>(() =>
                TrainingSplitHelper.ComputeChronologicalThreeWaySplit(rows, 0.10d, 0.10d));

            Assert.Contains("DateCreation", ex.Message);
        }

        [Fact]
        public void ChronologicalSplit_RejectsDuplicateTicketIds()
        {
            var rows = new List<SatisfactionData>
            {
                new SatisfactionData { TicketId = 1, DateCreation = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) },
                new SatisfactionData { TicketId = 1, DateCreation = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc) },
                new SatisfactionData { TicketId = 2, DateCreation = new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc) }
            };

            var ex = Assert.Throws<InvalidOperationException>(() =>
                TrainingSplitHelper.ComputeChronologicalThreeWaySplit(rows, 0.10d, 0.10d));

            Assert.Contains("TicketId", ex.Message, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void ChronologicalSplit_RejectsNullRows()
        {
            var rows = new List<SatisfactionData?>
            {
                null,
                new SatisfactionData { TicketId = 2, DateCreation = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) }
            };

            var ex = Assert.Throws<InvalidOperationException>(() =>
                TrainingSplitHelper.ComputeChronologicalThreeWaySplit(rows!, 0.10d, 0.10d));

            Assert.Contains("null", ex.Message, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void LegacyTwoWayChronologicalSplit_IsAvailableForDevelopment()
        {
            var rows = new List<SatisfactionData>
            {
                new SatisfactionData { TicketId = 1, DateCreation = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) },
                new SatisfactionData { TicketId = 2, DateCreation = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc) },
                new SatisfactionData { TicketId = 3, DateCreation = new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc) }
            };

            var (train, validation) = TrainingSplitHelper.ComputeChronologicalSplit(rows, 0.20d);

            Assert.Equal(new[] { 1, 2 }, train.Select(row => row.TicketId));
            Assert.Equal(new[] { 3 }, validation.Select(row => row.TicketId));
        }

        private sealed class NoOrderingRow
        {
            public int TicketId { get; set; }
            public int Value { get; set; }
        }

        private sealed class MissingDateCreationRow
        {
            public int TicketId { get; set; }
            public string Label { get; set; } = string.Empty;
        }

        private sealed class MissingTicketIdRow
        {
            public DateTime DateCreation { get; set; }
            public string Label { get; set; } = string.Empty;
        }

        private static string ComputeHash(HashSet<int> ids)
        {
            var payload = string.Join(",", ids.OrderBy(i => i).Select(i => i.ToString(CultureInfo.InvariantCulture)));
            using var sha = SHA256.Create();
            var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(payload));
            return Convert.ToHexString(bytes).ToLowerInvariant();
        }

        [Fact]
        public void ChronologicalSplit_Parity_Between_Trainer_Helper_And_AuditHarness()
        {
            var mlContext = new MLContext(seed: 0);
            var rows = new List<SatisfactionData>
            {
                new SatisfactionData { TicketId = 11, DateCreation = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc) },
                new SatisfactionData { TicketId = 12, DateCreation = new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc) },
                new SatisfactionData { TicketId = 13, DateCreation = new DateTime(2026, 1, 4, 0, 0, 0, DateTimeKind.Utc) },
                new SatisfactionData { TicketId = 14, DateCreation = new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc) },
                new SatisfactionData { TicketId = 15, DateCreation = new DateTime(2026, 1, 6, 0, 0, 0, DateTimeKind.Utc) },
                new SatisfactionData { TicketId = 16, DateCreation = new DateTime(2026, 1, 7, 0, 0, 0, DateTimeKind.Utc) },
                new SatisfactionData { TicketId = 17, DateCreation = new DateTime(2026, 1, 8, 0, 0, 0, DateTimeKind.Utc) },
                new SatisfactionData { TicketId = 18, DateCreation = new DateTime(2026, 1, 9, 0, 0, 0, DateTimeKind.Utc) },
                new SatisfactionData { TicketId = 19, DateCreation = new DateTime(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc) },
                new SatisfactionData { TicketId = 20, DateCreation = new DateTime(2026, 1, 11, 0, 0, 0, DateTimeKind.Utc) }
            };

            var dataView = mlContext.Data.LoadFromEnumerable(rows);
            var trainer = new TrainerService(
                mlContext,
                new DummyModelProvider(),
                Options.Create(new MlOptions()),
                NullLogger<TrainerService>.Instance,
                new CalibrationMonitor(NullLogger<CalibrationMonitor>.Instance),
                Mock.Of<SmartTickets.ML.Interfaces.IModelGenerationRuntime>(),
                null);
            var pipeline = new SatisfactionPipeline(Options.Create(new MlOptions()));
            var method = typeof(TrainerService).GetMethod("ChronologicalTrainValidationFinalTestSplit", BindingFlags.NonPublic | BindingFlags.Instance)!;

            var result = method.Invoke(trainer, new object[] { dataView, pipeline, 0.10d, 0.10d });
            var tuple = Assert.IsType<ValueTuple<Microsoft.ML.IDataView, Microsoft.ML.IDataView, Microsoft.ML.IDataView>>(result);
            var actualTrainIds = mlContext.Data.CreateEnumerable<SatisfactionData>(tuple.Item1, reuseRowObject: false).Select(r => r.TicketId).ToList();
            var actualValidationIds = mlContext.Data.CreateEnumerable<SatisfactionData>(tuple.Item2, reuseRowObject: false).Select(r => r.TicketId).ToList();
            var actualFinalTestIds = mlContext.Data.CreateEnumerable<SatisfactionData>(tuple.Item3, reuseRowObject: false).Select(r => r.TicketId).ToList();

            var helperSplit = TrainingSplitHelper.ComputeChronologicalThreeWaySplit(rows, 0.10d, 0.10d);
            var expectedTrain = helperSplit.Train.Select(r => r.TicketId).ToList();
            var expectedValidation = helperSplit.Validation.Select(r => r.TicketId).ToList();
            var expectedFinalTest = helperSplit.FinalTest.Select(r => r.TicketId).ToList();
            var audit = DatasetAuditHarness.AuditSatisfactionData(mlContext, dataView);

            Assert.Equal(expectedTrain, actualTrainIds);
            Assert.Equal(expectedValidation, actualValidationIds);
            Assert.Equal(expectedFinalTest, actualFinalTestIds);
            Assert.True(audit.SplitPass);
            Assert.Equal(expectedTrain.Count + expectedValidation.Count + expectedFinalTest.Count, rows.Count);
        }

        [Fact]
        public void CandidateBSplit_AssignsUniqueTicketsBeforeExpansionAndKeepsLandmarksTogether()
        {
            var tickets = new[]
            {
                new CurrentStateRow(1, new DateTime(2024, 4, 1), (int)SlaRiskDatasetSplit.Train),
                new CurrentStateRow(2, new DateTime(2025, 7, 1), (int)SlaRiskDatasetSplit.Validation),
                new CurrentStateRow(3, new DateTime(2026, 1, 1), (int)SlaRiskDatasetSplit.FinalTest)
            };

            var assignments = TrainingSplitHelper.AssignCandidateBSplits(tickets);
            Assert.Equal(SlaRiskDatasetSplit.Train, assignments[1]);
            Assert.Equal(SlaRiskDatasetSplit.Validation, assignments[2]);
            Assert.Equal(SlaRiskDatasetSplit.FinalTest, assignments[3]);

            var observations = new[]
            {
                tickets[0] with { LandmarkPct = 0.1f },
                tickets[0] with { LandmarkPct = 0.2f },
                tickets[1] with { LandmarkPct = 0.1f },
                tickets[2] with { LandmarkPct = 0.1f },
                tickets[2] with { LandmarkPct = 0.2f }
            };
            var split = TrainingSplitHelper.SplitCandidateBAssignedRows(observations);

            Assert.Equal(2, split.Train.Count);
            Assert.Single(split.Validation);
            Assert.Equal(2, split.FinalTest.Count);
            Assert.Single(split.Train.Select(row => row.TicketId).Distinct());
            Assert.Single(split.FinalTest.Select(row => row.TicketId).Distinct());
        }

        [Fact]
        public void CandidateBSplit_RejectsRepeatedTicketIdsBeforeExpansion()
        {
            var repeatedTickets = new[]
            {
                new CurrentStateRow(42, new DateTime(2025, 3, 1), (int)SlaRiskDatasetSplit.Train),
                new CurrentStateRow(42, new DateTime(2025, 3, 1), (int)SlaRiskDatasetSplit.Train)
            };

            var exception = Assert.Throws<InvalidOperationException>(() =>
                TrainingSplitHelper.AssignCandidateBSplits(repeatedTickets));

            Assert.Contains("unique TicketIds", exception.Message);
        }

        [Fact]
        public void CandidateBSplit_RejectsCrossSplitLandmarks()
        {
            var observations = new[]
            {
                new CurrentStateRow(42, new DateTime(2025, 3, 1), (int)SlaRiskDatasetSplit.Train, 0.1f),
                new CurrentStateRow(42, new DateTime(2025, 3, 1), (int)SlaRiskDatasetSplit.Validation, 0.2f)
            };

            Assert.Throws<InvalidOperationException>(() =>
                TrainingSplitHelper.SplitCandidateBAssignedRows(observations));
        }

        [Fact]
        public void PerTicketSampleWeight_SumsToOneAcrossEligibleLandmarks()
        {
            var eligibleLandmarkCount = 4;
            var weight = TrainingSplitHelper.ComputePerTicketSampleWeight(eligibleLandmarkCount);

            Assert.Equal(1f, Enumerable.Repeat(weight, eligibleLandmarkCount).Sum(), 6);
        }

        private sealed record CurrentStateRow(
            int TicketId,
            DateTime DateCreation,
            int DatasetSplit,
            float LandmarkPct = 0f);
    }
}
