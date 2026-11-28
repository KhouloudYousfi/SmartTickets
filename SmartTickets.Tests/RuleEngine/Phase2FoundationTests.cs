using SmartTickets.Core.DTOs.Report;
using SmartTickets.Core.Narrative;
using SmartTickets.Infrastructure.RuleEngine;
using SmartTickets.Infrastructure.Services;

namespace SmartTickets.Tests.RuleEngine;

public sealed class Phase2FoundationTests
{
    [Theory]
    [InlineData(DataNature.Observed)]
    [InlineData(DataNature.Derived)]
    [InlineData(DataNature.Predicted)]
    [InlineData(DataNature.ModelEvaluation)]
    [InlineData(DataNature.Configuration)]
    public void Every_contractual_data_nature_is_representable(DataNature nature)
    {
        var fact = CreateFact("fact", 1, nature, AvailabilityState.Available);

        Assert.Empty(NarrativeFactRules.Validate(fact));
        Assert.Equal(nature, fact.DataNature);
    }

    [Fact]
    public void Report_data_adapter_preserves_observed_data_and_temporal_context()
    {
        var reference = new DateTime(2026, 9, 17, 12, 0, 0, DateTimeKind.Utc);
        var context = CreateDataContext(reference);

        var facts = new ReportDataContextFactAdapter().Adapt(context);
        var total = Assert.Single(facts, fact => fact.Id == "report.total-tickets");

        Assert.Equal(DataNature.Observed, total.DataNature);
        Assert.Equal(AvailabilityState.Available, total.Availability);
        Assert.Equal("ReportDataQueryService", total.Source);
        Assert.Equal("report.analytics", total.Population.Id);
        Assert.Equal(new DateTimeOffset(reference), total.TemporalContext.AsOf);
        Assert.Equal($"report:{reference:O}", total.Provenance.TraceId);
    }

    [Fact]
    public void Report_data_adapter_preserves_missing_values_as_not_available()
    {
        var context = CreateDataContext(DateTime.UtcNow, averageSatisfaction: null);

        var fact = Assert.Single(
            new ReportDataContextFactAdapter().Adapt(context),
            item => item.Id == "report.average-satisfaction");

        Assert.Null(fact.Value);
        Assert.Equal(AvailabilityState.NotAvailable, fact.Availability);
    }

    [Fact]
    public void Predictive_adapter_never_labels_predictions_as_observed()
    {
        var result = new ReportPredictiveAggregationResult
        {
            PredictiveAsOf = new DateTime(2026, 9, 17, 12, 0, 0, DateTimeKind.Utc),
            Snapshots =
            [
                new ReportPredictionSnapshot
                {
                    TicketId = 10,
                    SlaProbability = 0.7f,
                    SatisfactionScore = 2.5f
                }
            ]
        };

        var facts = new ReportPredictiveAggregationFactAdapter().Adapt(result);

        Assert.Equal(
            DataNature.Derived,
            facts.Single(fact => fact.Id == "report.sla-risk-count").DataNature);
        Assert.Equal(
            DataNature.Derived,
            facts.Single(fact => fact.Id == "report.satisfaction-predicted-score-total").DataNature);
        Assert.All(
            facts.Where(fact => fact.Id.StartsWith("ticket.", StringComparison.Ordinal)),
            fact => Assert.Equal(DataNature.Predicted, fact.DataNature));
        Assert.Contains(facts, fact => fact.Id == "ticket.10.sla-risk");
        Assert.Contains(facts, fact => fact.Id == "ticket.10.satisfaction-prediction");
    }

    [Fact]
    public void Semantic_state_requires_rule_lineage_and_is_not_publishable_when_conflicted()
    {
        var population = new Population("tickets", "Tickets");
        var temporal = new TemporalContext(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
        var state = new SemanticState(
            "sla.state",
            "SIGNAL",
            AvailabilityState.Available,
            DataNature.Derived,
            population,
            temporal,
            new Evidence("evidence.state", EvidenceStrength.None, []),
            new Provenance("trace", ["source"], "rule.sla"),
            new RuleId("rule.sla"),
            new RuleVersion("1.0"),
            isConflicted: true);

        Assert.False(state.IsPublishable());
        Assert.Equal("rule.sla", state.Provenance.DerivationRuleId);
        Assert.Equal("1.0", state.RuleVersion.Value);
    }

    [Fact]
    public void Derived_semantic_state_is_not_publishable_with_inconsistent_rule_lineage()
    {
        var state = new SemanticState(
            "sla.state",
            "SIGNAL",
            AvailabilityState.Available,
            DataNature.Derived,
            new Population("tickets", "Tickets"),
            new TemporalContext(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch),
            new Evidence("evidence.state", EvidenceStrength.None, []),
            new Provenance("trace", ["source"], "rule.other"),
            new RuleId("rule.sla"),
            new RuleVersion("1.0"));

        Assert.False(state.IsPublishable());
    }

    [Fact]
    public void Derived_semantic_state_is_not_publishable_without_source_facts()
    {
        var state = new SemanticState(
            "sla.state",
            "SIGNAL",
            AvailabilityState.Available,
            DataNature.Derived,
            new Population("tickets", "Tickets"),
            new TemporalContext(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch),
            new Evidence("evidence.state", EvidenceStrength.None, []),
            new Provenance("trace", [], "rule.sla"),
            new RuleId("rule.sla"),
            new RuleVersion("1.0"));

        Assert.False(state.IsPublishable());
    }

    [Fact]
    public void Unsupported_runtime_nature_is_rejected_instead_of_normalized()
    {
        Assert.Throws<InvalidOperationException>(() =>
            NarrativeContractMappings.ParseDataNature("NOT_AVAILABLE"));
    }

    [Fact]
    public void Adapter_order_is_deterministic_for_prediction_snapshots()
    {
        var result = new ReportPredictiveAggregationResult
        {
            PredictiveAsOf = DateTime.UtcNow,
            Snapshots =
            [
                new ReportPredictionSnapshot { TicketId = 20, SlaProbability = 0.2f },
                new ReportPredictionSnapshot { TicketId = 10, SlaProbability = 0.1f }
            ]
        };

        var first = new ReportPredictiveAggregationFactAdapter().Adapt(result).Select(fact => fact.Id);
        var second = new ReportPredictiveAggregationFactAdapter().Adapt(result).Select(fact => fact.Id);

        Assert.Equal(first, second);
    }

    private static NarrativeFact CreateFact(
        string id,
        object? value,
        DataNature nature,
        AvailabilityState availability) =>
        new(
            id,
            value,
            nature,
            availability,
            "test",
            new Population("test", "Test"),
            new TemporalContext(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch),
            new Evidence("evidence", EvidenceStrength.None, []),
            new Provenance("trace", nature == DataNature.Derived ? ["source"] : [], nature == DataNature.Derived ? "rule" : null));

    private static ReportDataContext CreateDataContext(
        DateTime reference,
        double? averageSatisfaction = 4) =>
        new()
        {
            ReferenceTime = reference,
            RequestedFrom = reference.AddDays(-1),
            RequestedTo = reference,
            TotalTickets = 10,
            ActiveTickets = 6,
            ClosedTickets = 4,
            TicketsWithNotes = 2,
            ValidResolutionDurationCount = 4,
            CappedDurations = 0,
            AverageResolutionMinutes = 120,
            AverageSatisfaction = averageSatisfaction,
            ValidResolutionDurations = [60, 120],
            Workload = [],
            SlaCompliantCount = 3,
            SlaBreachedCount = 1
        };
}
