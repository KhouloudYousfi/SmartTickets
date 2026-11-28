namespace SmartTickets.Core.Narrative;

public enum PolicyStatus
{
    Resolved,
    Unresolved
}

public sealed record NarrativePolicy
{
    public NarrativePolicy(string policyId, PolicyStatus status, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(policyId);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        PolicyId = policyId;
        Status = status;
        Reason = reason;
    }

    public string PolicyId { get; }
    public PolicyStatus Status { get; }
    public string Reason { get; }
}

public interface INarrativePolicyRegistry
{
    bool IsPolicyResolved(string policyId);
    NarrativePolicy Get(string policyId);
}

public sealed class NarrativePolicyRegistry : INarrativePolicyRegistry
{
    private readonly IReadOnlyDictionary<string, NarrativePolicy> _policies;

    public NarrativePolicyRegistry(IEnumerable<NarrativePolicy>? policies = null)
    {
        var defaults = new[]
        {
            "BD-01", "BD-02", "BD-03", "BD-04", "BD-05", "BD-06",
            "BD-07", "BD-08", "BD-10", "BD-11"
        }.Select(id => new NarrativePolicy(
            id,
            PolicyStatus.Unresolved,
            "Business policy is not closed; dependent narrative output is not authorized."));

        _policies = (policies ?? defaults)
            .ToDictionary(policy => policy.PolicyId, StringComparer.Ordinal);
    }

    public bool IsPolicyResolved(string policyId) =>
        Get(policyId).Status == PolicyStatus.Resolved;

    public NarrativePolicy Get(string policyId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(policyId);
        return _policies.TryGetValue(policyId, out var policy)
            ? policy
            : throw new KeyNotFoundException($"Narrative policy '{policyId}' is not registered.");
    }
}

    /// <summary>
    /// The active project policy pack. Business decisions remain unresolved until
    /// they are explicitly closed.
    /// </summary>
    public sealed record ProjectPolicy
    {
        public const string PolicyId = "SmartTickets.ProjectPolicy";
        public const string PolicyVersion = "1.0";

        public ProjectPolicy(
            string id,
            string version,
            string status,
            IReadOnlyList<NarrativePolicy> policies,
            IReadOnlyDictionary<string, decimal>? thresholds = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            ArgumentException.ThrowIfNullOrWhiteSpace(version);
            ArgumentException.ThrowIfNullOrWhiteSpace(status);
            ArgumentNullException.ThrowIfNull(policies);
            Id = id;
            Version = version;
            Status = status;
            Policies = policies.ToDictionary(policy => policy.PolicyId, StringComparer.Ordinal);
            Thresholds = new Dictionary<string, decimal>(
                thresholds ?? new Dictionary<string, decimal>(StringComparer.Ordinal),
                StringComparer.Ordinal);
        }

        public string Id { get; }
        public string Version { get; }
        public string Status { get; }
        public IReadOnlyDictionary<string, NarrativePolicy> Policies { get; }
        public IReadOnlyDictionary<string, decimal> Thresholds { get; }

        public bool IsActive =>
            string.Equals(Status, "ACTIVE", StringComparison.OrdinalIgnoreCase);

        public static ProjectPolicy V1Active(IReadOnlyDictionary<string, decimal>? thresholds = null) =>
            new(
                PolicyId,
                PolicyVersion,
                "ACTIVE",
                Enumerable.Range(1, 11)
                    .Where(index => index != 9)
                    .Select(index => new NarrativePolicy(
                        $"BD-{index:D2}",
                        PolicyStatus.Unresolved,
                        $"Business decision BD-{index:D2} remains DECISION_REQUIRED."))
                    .ToArray(),
                thresholds);
    }

    /// <summary>
    /// Complete registry for the active project policy pack.
    /// </summary>
    public sealed class ProjectPolicyRegistry : INarrativePolicyRegistry
    {
        private readonly ProjectPolicy _policy;

        public ProjectPolicyRegistry(ProjectPolicy? policy = null)
        {
            _policy = policy ?? ProjectPolicy.V1Active();
            if (!_policy.IsActive)
                throw new InvalidOperationException("Only an ACTIVE project policy can be registered.");

            var missing = Enumerable.Range(1, 11)
                .Where(index => index != 9)
                .Select(index => $"BD-{index:D2}")
                .Where(id => !_policy.Policies.ContainsKey(id))
                .ToArray();
            if (missing.Length > 0)
                throw new InvalidOperationException(
                    $"Project policy is incomplete. Missing: {string.Join(", ", missing)}.");
        }

        public ProjectPolicy Policy => _policy;
        public IReadOnlyCollection<NarrativePolicy> Policies =>
            _policy.Policies.Values.OrderBy(policy => policy.PolicyId, StringComparer.Ordinal).ToArray();
        public IReadOnlyDictionary<string, decimal> Thresholds => _policy.Thresholds;

        public bool IsPolicyResolved(string policyId) =>
            Get(policyId).Status == PolicyStatus.Resolved;

        public NarrativePolicy Get(string policyId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(policyId);
            return _policy.Policies.TryGetValue(policyId, out var policy)
                ? policy
                : throw new KeyNotFoundException($"Project policy '{policyId}' is not registered.");
        }

        public bool TryGetThreshold(string thresholdId, out decimal threshold) =>
            _policy.Thresholds.TryGetValue(thresholdId, out threshold);
    }
