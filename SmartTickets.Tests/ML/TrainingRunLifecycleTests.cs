using SmartTickets.ML.Training;

namespace SmartTickets.Tests.ML;

public sealed class TrainingRunLifecycleTests
{
    [Fact]
    public void FinalTestLifecycle_TransitionsFromLockedToEvaluatedOnceWithoutDevelopmentUse()
    {
        var locked = FinalTestEvaluationLifecycle.Locked();

        Assert.Equal(TrainingRunStatuses.FinalTestLockedNotEvaluated, locked.Status);

        var evaluated = locked.EvaluateOnce();

        Assert.Equal(TrainingRunStatuses.FinalTestEvaluatedOnce, evaluated.Status);
        Assert.False(evaluated.UsedForSelection);
        Assert.False(evaluated.UsedForTuning);
        Assert.False(evaluated.UsedForCalibration);
        Assert.Throws<InvalidOperationException>(() => evaluated.EvaluateOnce());
    }

    [Fact]
    public void TrainingDecision_IdentifiesAcceptanceScopeInDecisionCode()
    {
        var execution = new TrainingDecision
        {
            Accepted = true,
            Reason = "TRAINING_EXECUTION_COMPLETED",
            AcceptanceScope = TrainingRunStatuses.TrainingExecutionAcceptanceScope
        };
        var quality = new TrainingDecision { Accepted = true };

        Assert.Equal("TRAINING_EXECUTION_COMPLETED", execution.DecisionCode);
        Assert.Equal("MODEL_QUALITY_ACCEPTED", quality.DecisionCode);
    }
}
