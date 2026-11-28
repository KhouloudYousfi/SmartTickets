using SmartTickets.Core.Narrative;

namespace SmartTickets.Infrastructure.RuleEngine;

public sealed class RuleEngine(IRuleRegistry registry) : IRuleEngine
{
    private readonly IRuleRegistry _registry = registry ?? throw new ArgumentNullException(nameof(registry));

    public RuleEngineResult Execute(
        IReadOnlyDictionary<string, NarrativeFact> facts,
        string traceId)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentException.ThrowIfNullOrWhiteSpace(traceId);

        var context = new RuleExecutionContext(facts, traceId);
        var evaluations = new List<RuleExecutionResult>();
        var findingCandidates = new List<RuleFindingCandidate>();
        var conflicts = new SortedSet<string>(StringComparer.Ordinal);
        var outputs = new Dictionary<string, RuleOutput>(StringComparer.Ordinal);

        foreach (var rule in _registry.GetExecutionOrder())
        {
            var missingInputs = rule.Metadata.InputFactIds
                .Where(input => context.Facts.ContainsKey(input) is false)
                .ToArray();
            if (missingInputs.Length > 0)
            {
                evaluations.Add(new RuleExecutionResult(
                    rule.Metadata.Id,
                    rule.Metadata.Version,
                    RuleEvaluationStatus.Skipped,
                    [],
                    [$"Missing inputs: {string.Join(", ", missingInputs)}"],
                    traceId));
                continue;
            }

            var evaluation = rule.Evaluate(context);
            evaluations.Add(evaluation);
            if (evaluation.Status == RuleEvaluationStatus.Succeeded)
            {
                findingCandidates.AddRange(
                    rule.CreateFindingCandidates(context, evaluation)
                        .Select(candidate => new RuleFindingCandidate(
                            candidate.Fact,
                            candidate.Statement,
                            rule.Metadata.RequiredPolicies)));
            }
            foreach (var output in evaluation.Outputs)
            {
                if (outputs.TryGetValue(output.Id, out var previous) &&
                    Equals(previous.Fact.Value, output.Fact.Value) is false)
                {
                    conflicts.Add(
                        $"Output '{output.Id}' conflicts between rules producing values '{previous.Fact.Value}' and '{output.Fact.Value}'.");
                }
                else
                {
                    outputs[output.Id] = output;
                }
            }
        }

        return new RuleEngineResult(
            evaluations,
            conflicts.ToArray(),
            conflicts.Count > 0 || evaluations.Any(static value => value.Status == RuleEvaluationStatus.ConflictDetected))
        {
            FindingCandidates = findingCandidates
                .OrderBy(static candidate => candidate.Fact.Id, StringComparer.Ordinal)
                .ToArray()
        };
    }
}
