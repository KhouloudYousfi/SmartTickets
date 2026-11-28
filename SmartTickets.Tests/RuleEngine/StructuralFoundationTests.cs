using SmartTickets.Core.Narrative;
using SmartTickets.Core.Rules;
using SmartTickets.Infrastructure.RuleEngine;

namespace SmartTickets.Tests.RuleEngine;

public sealed class StructuralFoundationTests
{
    [Fact]
    public void DerivedFact_requires_source_and_derivation_metadata()
    {
        var fact = new DerivedFact(
            "derived.volume",
            3,
            AvailabilityState.Available,
            "test",
            new Population("tickets", "Tickets"),
            new TemporalContext(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow),
            new Evidence("evidence", EvidenceStrength.Moderate, ["source"]),
            new Provenance("trace", ["source"]));

        var errors = NarrativeFactRules.Validate(fact);

        Assert.Contains(errors, error => error.Contains("derivation rule", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Unavailable_fact_with_value_is_rejected_without_converting_to_zero()
    {
        var fact = new NarrativeFact(
            "missing",
            0,
            DataNature.Observed,
            AvailabilityState.NotAvailable,
            "test",
            new Population("tickets", "Tickets"),
            new TemporalContext(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow),
            new Evidence("evidence", EvidenceStrength.None, []),
            new Provenance("trace", []));

        var errors = NarrativeFactRules.Validate(fact);

        Assert.Contains(errors, error => error.Contains("usable value", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Implicit_data_nature_conversion_is_rejected()
    {
        Assert.Throws<InvalidOperationException>(() =>
            NarrativeFactRules.EnsureNoForbiddenConversion(DataNature.Predicted, DataNature.Observed));
    }

    [Fact]
    public void Registry_returns_deterministic_dependency_order()
    {
        var registry = new RuleRegistry();
        registry.Register(TestRule("A", []));
        registry.Register(TestRule("B", ["A"]));
        registry.Register(TestRule("C", ["B"]));

        Assert.Equal(["A", "B", "C"], registry.GetExecutionOrder().Select(rule => rule.Metadata.Id.Value));
    }

    [Fact]
    public void Registry_rejects_duplicate_and_missing_dependencies()
    {
        var registry = new RuleRegistry();
        registry.Register(TestRule("A", []));

        Assert.Throws<InvalidOperationException>(() => registry.Register(TestRule("A", [])));
        Assert.Throws<InvalidOperationException>(() => registry.Register(TestRule("B", ["missing"])));
    }

    [Fact]
    public void Registry_rejects_dependency_cycles_in_a_batch()
    {
        var registry = new RuleRegistry();

        Assert.Throws<InvalidOperationException>(() =>
            registry.RegisterRange([TestRule("A", ["B"]), TestRule("B", ["A"])]));
    }

    [Fact]
    public void Engine_keeps_unresolved_output_conflicts_explicit()
    {
        var registry = new RuleRegistry();
        registry.Register(TestRule("A", [], "shared", 1));
        registry.Register(TestRule("B", [], "shared", 2));

        var result = new SmartTickets.Infrastructure.RuleEngine.RuleEngine(registry)
            .Execute(new Dictionary<string, NarrativeFact>(), "trace");

        Assert.True(result.HasUnresolvedConflict);
        Assert.Contains(result.Conflicts, conflict => conflict.Contains("shared", StringComparison.Ordinal));
    }

    [Fact]
    public void Historical_sla_uses_strict_greater_than()
    {
        Assert.False(SlaRules.IsBreached(119, 2));
        Assert.False(SlaRules.IsBreached(120, 2));
        Assert.True(SlaRules.IsBreached(121, 2));
    }

    private static StubRule TestRule(
        string id,
        IReadOnlyList<string> dependencies,
        string? outputId = null,
        int? outputValue = null) =>
        new(
            new RuleMetadata(
                new RuleId(id),
                new RuleVersion("1.0"),
                dependencies.Select(static value => new RuleId(value)).ToArray(),
                [],
                outputId is null ? [] : [outputId]),
            outputId is null
                ? null
                : new RuleOutput(
                    outputId,
                    new NarrativeFact(
                        outputId,
                        outputValue,
                        DataNature.Derived,
                        AvailabilityState.Available,
                        "test",
                        new Population("tickets", "Tickets"),
                        new TemporalContext(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch),
                        new Evidence("evidence", EvidenceStrength.Strong, []),
                        new Provenance("trace", ["input"], id))));

    private sealed record StubRule(RuleMetadata Metadata, RuleOutput? Output) : INarrativeRule
    {
        public RuleExecutionResult Evaluate(RuleExecutionContext context) =>
            new(
                Metadata.Id,
                Metadata.Version,
                RuleEvaluationStatus.Succeeded,
                Output is null ? [] : [Output],
                [],
                context.TraceId);
    }
}
