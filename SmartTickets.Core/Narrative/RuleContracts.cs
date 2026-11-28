namespace SmartTickets.Core.Narrative;

public sealed record RuleId
{
    public RuleId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value;
    }

    public string Value { get; }
    public override string ToString() => Value;
}

public sealed record RuleVersion
{
    public RuleVersion(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value;
    }

    public string Value { get; }
    public override string ToString() => Value;
}

public sealed record RuleMetadata
{
    public RuleMetadata(
        RuleId id,
        RuleVersion version,
        IReadOnlyList<RuleId> dependencies,
        IReadOnlyList<string> inputFactIds,
        IReadOnlyList<string> outputIds,
        IReadOnlyList<string>? requiredPolicies = null)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(dependencies);
        ArgumentNullException.ThrowIfNull(inputFactIds);
        ArgumentNullException.ThrowIfNull(outputIds);
        Id = id;
        Version = version;
        Dependencies = dependencies.OrderBy(static value => value.Value, StringComparer.Ordinal).ToArray();
        InputFactIds = inputFactIds.OrderBy(static value => value, StringComparer.Ordinal).ToArray();
        OutputIds = outputIds.OrderBy(static value => value, StringComparer.Ordinal).ToArray();
        RequiredPolicies = (requiredPolicies ?? Array.Empty<string>())
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static value => value, StringComparer.Ordinal)
            .ToArray();
    }

    public RuleId Id { get; }
    public RuleVersion Version { get; }
    public IReadOnlyList<RuleId> Dependencies { get; }
    public IReadOnlyList<string> InputFactIds { get; }
    public IReadOnlyList<string> OutputIds { get; }
    public IReadOnlyList<string> RequiredPolicies { get; }
}

public sealed record RuleExecutionContext
{
    public RuleExecutionContext(IReadOnlyDictionary<string, NarrativeFact> facts, string traceId)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentException.ThrowIfNullOrWhiteSpace(traceId);
        Facts = new Dictionary<string, NarrativeFact>(facts, StringComparer.Ordinal);
        TraceId = traceId;
    }

    public IReadOnlyDictionary<string, NarrativeFact> Facts { get; }
    public string TraceId { get; }
}

public sealed record RuleOutput
{
    public RuleOutput(string id, NarrativeFact fact)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(fact);
        Id = id;
        Fact = fact;
    }

    public string Id { get; }
    public NarrativeFact Fact { get; }
}

public sealed record RuleFindingCandidate
{
    public RuleFindingCandidate(NarrativeFact fact, string statement, IReadOnlyList<string> requiredPolicies)
    {
        ArgumentNullException.ThrowIfNull(fact);
        ArgumentException.ThrowIfNullOrWhiteSpace(statement);
        ArgumentNullException.ThrowIfNull(requiredPolicies);
        Fact = fact;
        Statement = statement;
        RequiredPolicies = requiredPolicies
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static value => value, StringComparer.Ordinal)
            .ToArray();
    }

    public NarrativeFact Fact { get; }
    public string Statement { get; }
    public IReadOnlyList<string> RequiredPolicies { get; }
}

public sealed record RuleExecutionResult
{
    public RuleExecutionResult(
        RuleId ruleId,
        RuleVersion ruleVersion,
        RuleEvaluationStatus status,
        IReadOnlyList<RuleOutput> outputs,
        IReadOnlyList<string> errors,
        string traceId)
    {
        ArgumentNullException.ThrowIfNull(ruleId);
        ArgumentNullException.ThrowIfNull(ruleVersion);
        ArgumentNullException.ThrowIfNull(outputs);
        ArgumentNullException.ThrowIfNull(errors);
        ArgumentException.ThrowIfNullOrWhiteSpace(traceId);
        RuleId = ruleId;
        RuleVersion = ruleVersion;
        Status = status;
        Outputs = outputs.OrderBy(static output => output.Id, StringComparer.Ordinal).ToArray();
        Errors = errors.OrderBy(static value => value, StringComparer.Ordinal).ToArray();
        TraceId = traceId;
    }

    public RuleId RuleId { get; }
    public RuleVersion RuleVersion { get; }
    public RuleEvaluationStatus Status { get; }
    public IReadOnlyList<RuleOutput> Outputs { get; }
    public IReadOnlyList<string> Errors { get; }
    public string TraceId { get; }
}

public interface INarrativeRule
{
    RuleMetadata Metadata { get; }

    RuleExecutionResult Evaluate(RuleExecutionContext context);

    IReadOnlyList<RuleFindingCandidate> CreateFindingCandidates(
        RuleExecutionContext context,
        RuleExecutionResult result) => [];
}

public sealed record RuleEngineResult
{
    public RuleEngineResult(
        IReadOnlyList<RuleExecutionResult> evaluations,
        IReadOnlyList<string> conflicts,
        bool hasUnresolvedConflict)
    {
        ArgumentNullException.ThrowIfNull(evaluations);
        ArgumentNullException.ThrowIfNull(conflicts);
        Evaluations = evaluations.OrderBy(static value => value.RuleId.Value, StringComparer.Ordinal).ToArray();
        Conflicts = conflicts.OrderBy(static value => value, StringComparer.Ordinal).ToArray();
        HasUnresolvedConflict = hasUnresolvedConflict;
    }

    public IReadOnlyList<RuleExecutionResult> Evaluations { get; }
    public IReadOnlyList<RuleFindingCandidate> FindingCandidates { get; init; } = [];
    public IReadOnlyList<string> Conflicts { get; }
    public bool HasUnresolvedConflict { get; }
}
