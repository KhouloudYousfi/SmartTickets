using SmartTickets.Core.Narrative;

namespace SmartTickets.Tests;

internal static class NarrativePolicyTestRegistry
{
    public static INarrativePolicyRegistry AllDecisionsResolved() =>
        WithUnresolvedDecisions();

    public static INarrativePolicyRegistry WithUnresolvedDecisions(params string[] unresolvedPolicyIds)
    {
        var unresolved = unresolvedPolicyIds.ToHashSet(StringComparer.Ordinal);
        return new NarrativePolicyRegistry(
            Enumerable.Range(1, 11)
                .Where(index => index != 9)
                .Select(index =>
                {
                    var policyId = $"BD-{index:D2}";
                    return new NarrativePolicy(
                        policyId,
                        unresolved.Contains(policyId) ? PolicyStatus.Unresolved : PolicyStatus.Resolved,
                        "Explicit test fixture status.");
                })
                .ToArray());
    }
}
