namespace SmartTickets.Core.Narrative;

public sealed record SemanticState
{
    public SemanticState(
        string stateId,
        object? stateValue,
        AvailabilityState availability,
        DataNature dataNature,
        Population population,
        TemporalContext temporalContext,
        Evidence evidence,
        Provenance provenance,
        RuleId ruleId,
        RuleVersion ruleVersion,
        bool isConflicted = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stateId);
        ArgumentNullException.ThrowIfNull(population);
        ArgumentNullException.ThrowIfNull(temporalContext);
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(provenance);
        ArgumentNullException.ThrowIfNull(ruleId);
        ArgumentNullException.ThrowIfNull(ruleVersion);
        if (availability == AvailabilityState.Available && stateValue is null)
        {
            throw new ArgumentException("Available semantic states must have a value.", nameof(stateValue));
        }

        if (availability != AvailabilityState.Available && stateValue is not null)
        {
            throw new ArgumentException(
                "Unavailable semantic states must not carry a usable value.",
                nameof(stateValue));
        }

        StateId = stateId;
        StateValue = stateValue;
        Availability = availability;
        DataNature = dataNature;
        Population = population;
        TemporalContext = temporalContext;
        Evidence = evidence;
        Provenance = provenance;
        RuleId = ruleId;
        RuleVersion = ruleVersion;
        IsConflicted = isConflicted;
    }

    public string StateId { get; }
    public object? StateValue { get; }
    public AvailabilityState Availability { get; }
    public DataNature DataNature { get; }
    public Population Population { get; }
    public TemporalContext TemporalContext { get; }
    public Evidence Evidence { get; }
    public Provenance Provenance { get; }
    public RuleId RuleId { get; }
    public RuleVersion RuleVersion { get; }
    public bool IsConflicted { get; }

    public bool IsPublishable()
    {
        if (IsConflicted || Availability != AvailabilityState.Available)
        {
            return false;
        }

        if (DataNature == DataNature.Derived &&
            (Provenance.SourceFactIds.Count == 0 ||
             !string.Equals(
                 Provenance.DerivationRuleId,
                 RuleId.Value,
                 StringComparison.Ordinal)))
        {
            return false;
        }

        return NarrativeFactRules.Validate(new NarrativeFact(
            StateId,
            StateValue,
            DataNature,
            Availability,
            $"rule:{RuleId}",
            Population,
            TemporalContext,
            Evidence,
            Provenance)).Count == 0;
    }
}
