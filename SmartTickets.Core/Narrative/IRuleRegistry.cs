namespace SmartTickets.Core.Narrative;

public interface IRuleRegistry
{
    IReadOnlyCollection<INarrativeRule> Rules { get; }

    void Register(INarrativeRule rule);

    INarrativeRule Get(RuleId id);

    IReadOnlyList<INarrativeRule> GetExecutionOrder();
}

public interface IRuleEngine
{
    RuleEngineResult Execute(
        IReadOnlyDictionary<string, NarrativeFact> facts,
        string traceId);
}
