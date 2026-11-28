namespace SmartTickets.Core.Narrative;

public interface INarrativeFactAdapter<in TSource>
{
    IReadOnlyList<NarrativeFact> Adapt(TSource source);
}

public static class NarrativeContractMappings
{
    public static DataNature ParseDataNature(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return value.Trim().ToUpperInvariant() switch
        {
            "OBSERVED" => DataNature.Observed,
            "DERIVED" => DataNature.Derived,
            "PREDICTED" => DataNature.Predicted,
            "MODELEVALUATION" or "MODEL_EVALUATION" => DataNature.ModelEvaluation,
            "CONFIGURATION" => DataNature.Configuration,
            "REFERENCE" => DataNature.Reference,
            _ => throw new InvalidOperationException($"Unsupported DataNature '{value}'.")
        };
    }

    public static AvailabilityState ParseAvailability(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return value.Trim().ToUpperInvariant() switch
        {
            "AVAILABLE" => AvailabilityState.Available,
            "INSUFFICIENT_DATA" => AvailabilityState.InsufficientData,
            "NOT_AVAILABLE" => AvailabilityState.NotAvailable,
            "INVALID" => AvailabilityState.Invalid,
            "FAILED" => AvailabilityState.Failed,
            "NOT_APPLICABLE" => AvailabilityState.NotApplicable,
            _ => throw new InvalidOperationException($"Unsupported AvailabilityState '{value}'.")
        };
    }
}
