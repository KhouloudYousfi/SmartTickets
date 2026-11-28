using System.Text.Json;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Training;
using Xunit;

namespace SmartTickets.Tests.ML;

public sealed class TrainingLifecycleTests
{
    [Fact]
    public void RejectedCannotBecomeAccepted()
    {
        var rejected = TrainingLifecycle.Trained().Evaluate().Reject();

        Assert.Throws<InvalidOperationException>(() => rejected.Accept());
    }

    [Fact]
    public void AcceptanceRequiresEvaluation()
    {
        var trained = TrainingLifecycle.Trained();

        Assert.Throws<InvalidOperationException>(() => trained.Accept());
    }

    [Fact]
    public void DecisionCodeReflectsDefaultModelQualityAcceptanceScope()
    {
        var accepted = new TrainingDecision { Accepted = true };
        var rejected = new TrainingDecision { Accepted = false };

        Assert.Equal(TrainingRunStatuses.ModelQualityAcceptanceScope, accepted.AcceptanceScope);
        Assert.Equal("MODEL_QUALITY_ACCEPTED", accepted.DecisionCode);
        Assert.Equal("MODEL_QUALITY_NOT_ACCEPTED", rejected.DecisionCode);
    }

    [Fact]
    public void AcceptedLifecycleSerializesCanonicalModelQualityDecision()
    {
        var metadata = new ModelMetadata
        {
            Name = "Satisfaction",
            Lifecycle = TrainingLifecycle.Trained().Evaluate().Accept(),
            Decision = new TrainingDecision { Accepted = true, Reason = "MODEL_QUALITY_GATE_PASSED" }
        };

        var json = JsonSerializer.Serialize(metadata);
        var roundTrip = JsonSerializer.Deserialize<ModelMetadata>(json);

        Assert.NotNull(roundTrip);
        Assert.Equal(TrainingLifecycleState.Accepted, roundTrip!.Lifecycle!.State);
        Assert.Equal(TrainingRunStatuses.ModelQualityAcceptanceScope, roundTrip.Decision!.AcceptanceScope);
        Assert.Equal("MODEL_QUALITY_ACCEPTED", roundTrip.Decision.DecisionCode);
    }

    [Fact]
    public void ProvenanceSurvivesMetadataSerialization()
    {
        var metadata = new ModelMetadata
        {
            Name = "Satisfaction",
            TrainingRunId = "run-1",
            DatasetProvenance = new TrainingDatasetProvenance
            {
                DatasetSnapshotId = "snapshot-1",
                SourceIdentity = "db_helpdesk",
                RowCount = 42,
                PopulationIdentityHash = "population-1",
                FeatureInputVersion = "features-1",
                LabelGenerationVersion = "labels-1"
            }
        };

        var roundTrip = JsonSerializer.Deserialize<ModelMetadata>(JsonSerializer.Serialize(metadata));

        Assert.NotNull(roundTrip);
        Assert.Equal("run-1", roundTrip!.TrainingRunId);
        Assert.Equal("snapshot-1", roundTrip.DatasetProvenance!.DatasetSnapshotId);
        Assert.Equal(42, roundTrip.DatasetProvenance.RowCount);
    }
}
