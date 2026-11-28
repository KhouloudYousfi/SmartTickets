namespace SmartTickets.ML.Training;

using Microsoft.ML;
using System.Security.Cryptography;
using System.Text;

public enum TrainingLifecycleState
{
    Trained,
    Evaluated,
    Rejected,
    Accepted
}

public static class TrainingRunStatuses
{
    public const string FinalTestLockedNotEvaluated = "FINALTEST_LOCKED_NOT_EVALUATED";
    public const string FinalTestEvaluatedOnce = "FINALTEST_EVALUATED_ONCE";
    public const string TrainingExecutionAcceptanceScope = "TRAINING_EXECUTION";
    public const string ModelQualityAcceptanceScope = "MODEL_QUALITY_GATE";
}

public sealed record FinalTestEvaluationLifecycle
{
    public string Status { get; }
    public bool UsedForSelection => false;
    public bool UsedForTuning => false;
    public bool UsedForCalibration => false;

    private FinalTestEvaluationLifecycle(string status)
    {
        Status = status;
    }

    public static FinalTestEvaluationLifecycle Locked()
        => new(TrainingRunStatuses.FinalTestLockedNotEvaluated);

    public FinalTestEvaluationLifecycle EvaluateOnce()
    {
        if (Status != TrainingRunStatuses.FinalTestLockedNotEvaluated)
        {
            throw new InvalidOperationException(
                $"FinalTest cannot transition to evaluated from status '{Status}'.");
        }

        return new FinalTestEvaluationLifecycle(TrainingRunStatuses.FinalTestEvaluatedOnce);
    }
}

public sealed record TrainingLifecycle
{
    public TrainingLifecycleState State { get; }

    [System.Text.Json.Serialization.JsonConstructor]
    private TrainingLifecycle(TrainingLifecycleState state)
    {
        State = state;
        Validate();
    }

    public static TrainingLifecycle Trained()
        => new(TrainingLifecycleState.Trained);

    public TrainingLifecycle Evaluate()
    {
        if (State != TrainingLifecycleState.Trained)
            throw new InvalidOperationException($"Evaluation is not allowed from lifecycle state '{State}'.");

        return new TrainingLifecycle(TrainingLifecycleState.Evaluated);
    }

    public TrainingLifecycle Reject()
    {
        if (State != TrainingLifecycleState.Evaluated)
            throw new InvalidOperationException($"Rejection is not allowed from lifecycle state '{State}'.");

        return new TrainingLifecycle(TrainingLifecycleState.Rejected);
    }

    public TrainingLifecycle Accept()
    {
        if (State != TrainingLifecycleState.Evaluated)
            throw new InvalidOperationException($"Acceptance is not allowed from lifecycle state '{State}'.");

        return new TrainingLifecycle(TrainingLifecycleState.Accepted);
    }

    private void Validate()
    {
        if (State is not (TrainingLifecycleState.Trained
            or TrainingLifecycleState.Evaluated
            or TrainingLifecycleState.Rejected
            or TrainingLifecycleState.Accepted))
            throw new InvalidOperationException($"Unsupported lifecycle state '{State}'.");
    }
}

public sealed record TrainingRunContext
{
    public string TrainingRunId { get; init; } = Guid.NewGuid().ToString("N");
    public string? TrainingBatchId { get; init; }
    public string ModelName { get; init; } = string.Empty;
    public DateTime StartedAtUtc { get; init; } = DateTime.UtcNow;
    public TrainingDatasetProvenance Dataset { get; init; } = TrainingDatasetProvenance.Unknown;
    public int? TrainSamples { get; init; }
    public int? ValidationSamples { get; init; }
    public int? FinalTestSamples { get; init; }
    public string? TrainingSourceGitHead { get; init; }
    public string? TrainingSourceGitBranch { get; init; }
    public bool? TrainingSourceDirty { get; init; }
    public string? TrainingSourceFilesSha256 { get; init; }
    public string? TrainingSourceFileParityStatus { get; init; }
    public int? TrainingSourceExpectedFileCount { get; init; }
    public int? TrainingSourceVerifiedFileCount { get; init; }
    public string? TrainingSourceSnapshotPath { get; init; }
    public string? TrainingSourceSnapshotSha256 { get; init; }
    public DateTimeOffset? TrainingSourceSnapshotTimestampUtc { get; init; }
    public string? TrainingSourceSnapshotStatus { get; init; }
    public string? TrainingSourceSnapshotGitHead { get; init; }
    public string? TrainingSourceSnapshotGitBranch { get; init; }
    public bool? TrainingSourceSnapshotDirty { get; init; }
}

public sealed record TrainingSourceSnapshotBinding
{
    public required string Path { get; init; }
    public required string Sha256 { get; init; }
    public required DateTimeOffset TimestampUtc { get; init; }
    public required string GitHead { get; init; }
    public required string GitBranch { get; init; }
    public required bool WorktreeDirty { get; init; }
    public required string Status { get; init; }
    public required string FileParityStatus { get; init; }
    public required int ExpectedReleaseRelevantFileCount { get; init; }
    public required int VerifiedReleaseRelevantFileCount { get; init; }
    public required string SourceFilesSha256 { get; init; }
    public required string CurrentGitHead { get; init; }
    public required string CurrentGitBranch { get; init; }
    public required bool CurrentWorktreeDirty { get; init; }
}

public sealed record TrainingSplitCounts(int TotalSamples, int TrainSamples, int ValidationSamples, int FinalTestSamples)
{
    public static TrainingSplitCounts Create(
        long totalSamples,
        double validationFraction,
        double finalTestFraction)
    {
        if (totalSamples < 0 || validationFraction < 0d || finalTestFraction < 0d
            || validationFraction + finalTestFraction >= 1d)
        {
            throw new ArgumentOutOfRangeException(nameof(totalSamples), "Training split configuration is invalid.");
        }

        var validation = (int)Math.Floor(totalSamples * validationFraction);
        var finalTest = (int)Math.Floor(totalSamples * finalTestFraction);
        var train = checked((int)totalSamples) - validation - finalTest;
        var result = new TrainingSplitCounts(checked((int)totalSamples), train, validation, finalTest);

        if (result.TrainSamples + result.ValidationSamples + result.FinalTestSamples != result.TotalSamples)
            throw new InvalidOperationException("Training split counters do not reconcile with the source row count.");

        return result;
    }
}

public sealed record TrainingDatasetProvenance
{
    public string DatasetSnapshotId { get; init; } = string.Empty;
    public string SourceIdentity { get; init; } = string.Empty;
    public DateTime ExtractedAtUtc { get; init; }
    public long RowCount { get; init; }
    public string PopulationIdentityHash { get; init; } = string.Empty;
    public string FeatureInputVersion { get; init; } = string.Empty;
    public string LabelGenerationVersion { get; init; } = string.Empty;

    public static TrainingDatasetProvenance Unknown { get; } = new()
    {
        DatasetSnapshotId = "UNKNOWN",
        SourceIdentity = "UNKNOWN",
        FeatureInputVersion = "UNKNOWN",
        LabelGenerationVersion = "UNKNOWN"
    };

    public static TrainingDatasetProvenance FromDataView(
        IDataView data,
        string modelName,
        string featureInputVersion,
        string labelGenerationVersion)
    {
        ArgumentNullException.ThrowIfNull(data);
        var rowCount = 0L;
        var populationIds = new List<int>();
        var ticketIdColumn = data.Schema.GetColumnOrNull("TicketId");
        ValueGetter<int>? ticketIdGetter = null;
        using var cursor = data.GetRowCursor(data.Schema);
        if (ticketIdColumn.HasValue)
            ticketIdGetter = cursor.GetGetter<int>(ticketIdColumn.Value);

        var ticketId = 0;
        while (cursor.MoveNext())
        {
            rowCount++;
            if (ticketIdGetter is not null)
            {
                ticketIdGetter(ref ticketId);
                populationIds.Add(ticketId);
            }
        }

        var schema = string.Join("|", data.Schema.Select(column => $"{column.Name}:{column.Type}"));
        var populationIdentity = populationIds.Count == rowCount
            ? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(",", populationIds))))
            : "UNAVAILABLE";
        var identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{modelName}|{schema}|{rowCount}|{populationIdentity}")));
        return new TrainingDatasetProvenance
        {
            DatasetSnapshotId = identity,
            SourceIdentity = "TrainingDataProvider",
            ExtractedAtUtc = DateTime.UtcNow,
            RowCount = rowCount,
            PopulationIdentityHash = populationIdentity,
            FeatureInputVersion = featureInputVersion,
            LabelGenerationVersion = labelGenerationVersion
        };
    }
}

public sealed record TrainingDecisionCriterion(
    string Name,
    double? CandidateValue,
    double? ReferenceValue,
    double RequiredThreshold,
    double? ActualDelta,
    bool Passed,
    string Reason);

public sealed record TrainingDecision
{
    /// <summary>
    /// Outcome within AcceptanceScope; it does not by itself authorize production promotion.
    /// </summary>
    public bool Accepted { get; init; }
    public string Reason { get; init; } = string.Empty;
    public string AcceptanceScope { get; init; } = TrainingRunStatuses.ModelQualityAcceptanceScope;
    public IReadOnlyList<TrainingDecisionCriterion> Criteria { get; init; } =
        Array.Empty<TrainingDecisionCriterion>();
    public string DecisionCode => AcceptanceScope switch
    {
        TrainingRunStatuses.TrainingExecutionAcceptanceScope => Accepted ? "TRAINING_EXECUTION_COMPLETED" : "TRAINING_EXECUTION_NOT_COMPLETED",
        _ => Accepted ? "MODEL_QUALITY_ACCEPTED" : "MODEL_QUALITY_NOT_ACCEPTED"
    };
}
