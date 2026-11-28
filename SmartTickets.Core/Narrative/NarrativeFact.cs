namespace SmartTickets.Core.Narrative;

public sealed record Population
{
    public Population(string id, string description)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        Id = id;
        Description = description;
    }

    public string Id { get; }
    public string Description { get; }
}

public sealed record TemporalContext
{
    public TemporalContext(DateTimeOffset from, DateTimeOffset to, DateTimeOffset asOf, string timeZone = "UTC")
    {
        if (to < from)
        {
            throw new ArgumentException("TemporalContext.To must not precede From.", nameof(to));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(timeZone);
        From = from;
        To = to;
        AsOf = asOf;
        TimeZone = timeZone;
    }

    public DateTimeOffset From { get; }
    public DateTimeOffset To { get; }
    public DateTimeOffset AsOf { get; }
    public string TimeZone { get; }
}

public sealed record Evidence
{
    public Evidence(
        string? id,
        EvidenceStrength strength,
        IReadOnlyList<string> sourceIds,
        bool isAvailable = true)
    {
        if (isAvailable)
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
        Id = id;
        Strength = strength;
        IsAvailable = isAvailable;
        SourceIds = sourceIds?.Where(static value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static value => value, StringComparer.Ordinal)
            .ToArray()
            ?? throw new ArgumentNullException(nameof(sourceIds));
    }

    public string? Id { get; }
    public EvidenceStrength Strength { get; }
    public bool IsAvailable { get; }
    public IReadOnlyList<string> SourceIds { get; }
}

public sealed record Provenance
{
    public Provenance(
        string traceId,
        IReadOnlyList<string> sourceFactIds,
        string? derivationRuleId = null,
        string? derivationRuleVersion = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(traceId);
        TraceId = traceId;
        DerivationRuleId = derivationRuleId;
        DerivationRuleVersion = derivationRuleVersion;
        SourceFactIds = sourceFactIds?.Where(static value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static value => value, StringComparer.Ordinal)
            .ToArray()
            ?? throw new ArgumentNullException(nameof(sourceFactIds));
    }

    public string TraceId { get; }
    public IReadOnlyList<string> SourceFactIds { get; }
    public string? DerivationRuleId { get; }
    public string? DerivationRuleVersion { get; }
}

public record NarrativeFact
{
    public NarrativeFact(
        string id,
        object? value,
        DataNature dataNature,
        AvailabilityState availability,
        string source,
        Population population,
        TemporalContext temporalContext,
        Evidence evidence,
        Provenance provenance)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentNullException.ThrowIfNull(population);
        ArgumentNullException.ThrowIfNull(temporalContext);
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(provenance);
        Id = id;
        Value = value;
        DataNature = dataNature;
        Availability = availability;
        Source = source;
        Population = population;
        TemporalContext = temporalContext;
        Evidence = evidence;
        Provenance = provenance;
    }

    public string Id { get; }
    public object? Value { get; }
    public DataNature DataNature { get; }
    public AvailabilityState Availability { get; }
    public string Source { get; }
    public Population Population { get; }
    public TemporalContext TemporalContext { get; }
    public Evidence Evidence { get; }
    public Provenance Provenance { get; }
}

public sealed record DerivedFact(
    string Id,
    object? Value,
    AvailabilityState Availability,
    string Source,
    Population Population,
    TemporalContext TemporalContext,
    Evidence Evidence,
    Provenance Provenance)
    : NarrativeFact(
        Id,
        Value,
        DataNature.Derived,
        Availability,
        Source,
        Population,
        TemporalContext,
        Evidence,
        Provenance);

public static class NarrativeFactRules
{
    public static IReadOnlyList<string> Validate(NarrativeFact fact)
        => Validate(fact, null);

    public static IReadOnlyList<string> Validate(
        NarrativeFact fact,
        IReadOnlySet<string>? availableFactIds)
    {
        ArgumentNullException.ThrowIfNull(fact);
        var errors = new List<string>();

        if (fact.Provenance.SourceFactIds.Count == 0 && fact.DataNature == DataNature.Derived)
        {
            errors.Add("Derived facts require at least one source fact.");
        }

        if (fact.Availability == AvailabilityState.Available && fact.Value is null)
        {
            errors.Add("Available facts must have a value.");
        }

        if (fact.Availability != AvailabilityState.Available && fact.Value is not null)
        {
            errors.Add("Unavailable facts must not carry a usable value.");
        }

        if (fact.DataNature == DataNature.Derived &&
            fact.Provenance.DerivationRuleId is null)
        {
            errors.Add("Derived facts require a derivation rule identifier.");
        }

        if (availableFactIds is not null)
        {
            errors.AddRange(
                fact.Provenance.SourceFactIds
                    .Where(sourceFactId => !availableFactIds.Contains(sourceFactId))
                    .Select(sourceFactId => $"Unknown source fact: {sourceFactId}."));
        }

        if (fact.Evidence.IsAvailable && fact.Evidence.Id is null)
        {
            errors.Add("Available evidence requires an identifier.");
        }

        if (!fact.Evidence.IsAvailable)
        {
            errors.Add("Fact evidence is not available for canonical publication.");
        }

        return errors;
    }

    public static void EnsureNoForbiddenConversion(DataNature source, DataNature target)
    {
        if (source != target)
        {
            throw new InvalidOperationException(
                $"Implicit DataNature conversion is forbidden: {source} -> {target}.");
        }
    }
}
