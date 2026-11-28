namespace SmartTickets.Core.Narrative;

public enum DataNature
{
    Observed,
    Derived,
    Predicted,
    ModelEvaluation,
    Configuration,
    Reference
}

public enum AvailabilityState
{
    Available,
    InsufficientData,
    NotAvailable,
    Invalid,
    Failed,
    NotApplicable
}

public enum EvidenceStrength
{
    None,
    Weak,
    Moderate,
    Strong
}

public enum RuleEvaluationStatus
{
    Succeeded,
    Skipped,
    Failed,
    ConflictDetected
}
