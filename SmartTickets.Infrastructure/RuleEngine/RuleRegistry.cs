using SmartTickets.Core.Narrative;

namespace SmartTickets.Infrastructure.RuleEngine;

public sealed class RuleRegistry : IRuleRegistry
{
    private readonly Dictionary<string, INarrativeRule> _rules = new(StringComparer.Ordinal);

    public IReadOnlyCollection<INarrativeRule> Rules =>
        _rules.Values.OrderBy(static rule => rule.Metadata.Id.Value, StringComparer.Ordinal).ToArray();

    public void Register(INarrativeRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var metadata = rule.Metadata;

        if (_rules.ContainsKey(metadata.Id.Value))
        {
            throw new InvalidOperationException($"Rule '{metadata.Id}' is already registered.");
        }

        if (metadata.Dependencies.Any(dependency => dependency == metadata.Id))
        {
            throw new InvalidOperationException($"Rule '{metadata.Id}' cannot depend on itself.");
        }

        if (metadata.Dependencies.Any(dependency => _rules.ContainsKey(dependency.Value) is false))
        {
            var missing = metadata.Dependencies
                .Where(dependency => _rules.ContainsKey(dependency.Value) is false)
                .Select(static dependency => dependency.Value);
            throw new InvalidOperationException(
                $"Rule '{metadata.Id}' has missing dependencies: {string.Join(", ", missing)}.");
        }

        _rules.Add(metadata.Id.Value, rule);
        try
        {
            _ = GetExecutionOrder();
        }
        catch
        {
            _rules.Remove(metadata.Id.Value);
            throw;
        }
    }

    public void RegisterRange(IEnumerable<INarrativeRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var batch = rules.ToArray();
        if (batch.Length == 0)
        {
            return;
        }

        var batchIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in batch)
        {
            ArgumentNullException.ThrowIfNull(rule);
            if (batchIds.Add(rule.Metadata.Id.Value) is false ||
                _rules.ContainsKey(rule.Metadata.Id.Value))
            {
                throw new InvalidOperationException($"Rule '{rule.Metadata.Id}' is already registered.");
            }
        }

        var missing = batch
            .SelectMany(rule => rule.Metadata.Dependencies)
            .Where(dependency =>
                _rules.ContainsKey(dependency.Value) is false &&
                batchIds.Contains(dependency.Value) is false)
            .Select(static dependency => dependency.Value)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static value => value, StringComparer.Ordinal)
            .ToArray();
        if (missing.Length > 0)
        {
            throw new InvalidOperationException($"Missing dependencies: {string.Join(", ", missing)}.");
        }

        foreach (var rule in batch)
        {
            _rules.Add(rule.Metadata.Id.Value, rule);
        }

        try
        {
            _ = GetExecutionOrder();
        }
        catch
        {
            foreach (var rule in batch)
            {
                _rules.Remove(rule.Metadata.Id.Value);
            }

            throw;
        }
    }

    public INarrativeRule Get(RuleId id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return _rules.TryGetValue(id.Value, out var rule)
            ? rule
            : throw new KeyNotFoundException($"Rule '{id}' is not registered.");
    }

    public IReadOnlyList<INarrativeRule> GetExecutionOrder()
    {
        var state = new Dictionary<string, VisitState>(StringComparer.Ordinal);
        var ordered = new List<INarrativeRule>();

        foreach (var rule in Rules)
        {
            Visit(rule.Metadata.Id.Value);
        }

        return ordered;

        void Visit(string id)
        {
            if (state.TryGetValue(id, out var current) is false)
            {
                current = default;
            }
            else if (current == VisitState.Visiting)
            {
                throw new InvalidOperationException($"Rule dependency cycle detected at '{id}'.");
            }

            if (current == VisitState.Visited)
            {
                return;
            }

            state[id] = VisitState.Visiting;
            foreach (var dependency in Get(new RuleId(id)).Metadata.Dependencies)
            {
                Visit(dependency.Value);
            }

            state[id] = VisitState.Visited;
            ordered.Add(Get(new RuleId(id)));
        }
    }

    private enum VisitState
    {
        Visiting,
        Visited
    }
}
