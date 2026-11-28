namespace SmartTickets.Core.Narrative;

public enum NarrativePublicationStatus
{
    Published,
    NotAuthorized,
    NotAvailable,
    Failed
}

public sealed record NarrativeFinding
{
    public NarrativeFinding(
        string id,
        string sourceFactId,
        string statement,
        NarrativePublicationStatus status,
        string reason,
        IReadOnlyList<string> requiredPolicies)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFactId);
        ArgumentException.ThrowIfNullOrWhiteSpace(statement);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ArgumentNullException.ThrowIfNull(requiredPolicies);
        Id = id;
        SourceFactId = sourceFactId;
        Statement = statement;
        Status = status;
        Reason = reason;
        RequiredPolicies = requiredPolicies;
    }

    public string Id { get; }
    public string SourceFactId { get; }
    public string Statement { get; }
    public NarrativePublicationStatus Status { get; }
    public string Reason { get; }
    public IReadOnlyList<string> RequiredPolicies { get; }
}

public sealed class FindingGate(INarrativePolicyRegistry policies)
{
    private readonly INarrativePolicyRegistry _policies =
        policies ?? throw new ArgumentNullException(nameof(policies));

    public NarrativeFinding Evaluate(
        NarrativeFact fact,
        string statement,
        IEnumerable<string> requiredPolicies)
    {
        ArgumentNullException.ThrowIfNull(fact);
        ArgumentException.ThrowIfNullOrWhiteSpace(statement);
        ArgumentNullException.ThrowIfNull(requiredPolicies);

        var policyIds = requiredPolicies
            .Distinct(StringComparer.Ordinal)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();
        var semanticErrors = NarrativeFactRules.Validate(fact);
        if (fact.Availability == AvailabilityState.Failed)
        {
            return Create(NarrativePublicationStatus.Failed, "PREDICTION_OR_SOURCE_FAILED");
        }

        if (fact.Availability != AvailabilityState.Available)
        {
            return Create(NarrativePublicationStatus.NotAvailable, "FACT_NOT_AVAILABLE");
        }

        if (semanticErrors.Count > 0)
        {
            return Create(NarrativePublicationStatus.NotAuthorized, "INVALID_SEMANTIC_STATE");
        }

        var unresolved = policyIds
            .Where(policyId => !_policies.IsPolicyResolved(policyId))
            .ToArray();
        return unresolved.Length > 0
            ? Create(NarrativePublicationStatus.NotAuthorized, $"POLICY_UNRESOLVED:{string.Join(",", unresolved)}")
            : Create(NarrativePublicationStatus.Published, "AUTHORIZED");

        NarrativeFinding Create(NarrativePublicationStatus status, string reason) =>
            new(
                fact.Id,
                fact.Id,
                statement,
                status,
                reason,
                policyIds);
    }

    /// <summary>
    /// Publishes an analytically demonstrated fact without applying normative
    /// business-policy gates. Policies are evaluated later when a finding is
    /// converted into a recommendation or an action plan item.
    /// </summary>
    public NarrativeFinding EvaluateDescriptive(
        NarrativeFact fact,
        string statement,
        IEnumerable<string> requiredPolicies)
    {
        ArgumentNullException.ThrowIfNull(fact);
        ArgumentException.ThrowIfNullOrWhiteSpace(statement);
        ArgumentNullException.ThrowIfNull(requiredPolicies);

        var policyIds = requiredPolicies
            .Distinct(StringComparer.Ordinal)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();
        var semanticErrors = NarrativeFactRules.Validate(fact);
        if (fact.Availability == AvailabilityState.Failed)
            return Create(NarrativePublicationStatus.Failed, "PREDICTION_OR_SOURCE_FAILED");
        if (fact.Availability != AvailabilityState.Available)
            return Create(NarrativePublicationStatus.NotAvailable, "FACT_NOT_AVAILABLE");
        if (semanticErrors.Count > 0)
            return Create(NarrativePublicationStatus.NotAvailable, "INVALID_SEMANTIC_STATE");

        return Create(NarrativePublicationStatus.Published, "DESCRIPTIVE_FACT_DEMONSTRATED");

        NarrativeFinding Create(NarrativePublicationStatus status, string reason) =>
            new(
                fact.Id,
                fact.Id,
                statement,
                status,
                reason,
                policyIds);
    }
}
