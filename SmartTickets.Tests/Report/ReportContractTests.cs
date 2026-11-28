using System.Text.Json;
using SmartTickets.Core.DTOs.Report;
using SmartTickets.Core.Narrative;
using SmartTickets.Infrastructure.RuleEngine;
using SmartTickets.Infrastructure.Services;

namespace SmartTickets.Tests.Report;

public sealed class ReportContractTests
{
    [Fact]
    public void Report_response_json_keeps_action_plan_and_block_contracts_even_when_empty()
    {
        var response = new ReportResponseDto();
        response.CanonicalRecommendations.Add(new ReportRecommendationDto
        {
            Id = "recommendation.review",
            FindingId = "finding.current-sla",
            EvidenceIds = ["evidence.current-sla"],
            RecommendationClass = ReportRecommendationDto.HumanReviewClass,
            ActionPlanState = "NONE",
            Status = "AVAILABLE"
        });
        response.PolicyBlockedRecommendations.Add(new ReportPolicyBlockedRecommendationDto
        {
            Id = "blocked.resolution",
            FindingId = "finding.resolution",
            FindingType = "RESOLUTION_TAIL",
            RecommendationState = "MATERIAL_TAIL",
            ActionPlanState = "RESOLUTION_CORRECTIVE_ACTION",
            UnresolvedPolicyIds = ["BD-01", "BD-02", "BD-06"],
            EvidenceIds = ["evidence.resolution"],
            SourceInsightIds = ["ANALYTIC_RESOLUTION_OBSERVED"]
        });

        var json = JsonSerializer.Serialize(
            response,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var document = JsonDocument.Parse(json);

        Assert.True(document.RootElement.TryGetProperty("canonicalRecommendations", out var recommendations));
        Assert.Equal("HUMAN_REVIEW", recommendations[0].GetProperty("recommendationClass").GetString());
        Assert.Equal("NONE", recommendations[0].GetProperty("actionPlanState").GetString());

        Assert.True(document.RootElement.TryGetProperty("policyBlockedRecommendations", out var blocked));
        Assert.Equal("finding.resolution", blocked[0].GetProperty("findingId").GetString());
        Assert.Equal("evidence.resolution", blocked[0].GetProperty("evidenceIds")[0].GetString());
        Assert.Equal("BD-06", blocked[0].GetProperty("unresolvedPolicyIds")[2].GetString());

        Assert.True(document.RootElement.TryGetProperty("canonicalActionPlan", out var actions));
        Assert.Equal(JsonValueKind.Array, actions.ValueKind);
        Assert.Equal(0, actions.GetArrayLength());

        var emptyJson = JsonSerializer.Serialize(
            new ReportResponseDto(),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var emptyDocument = JsonDocument.Parse(emptyJson);
        Assert.True(emptyDocument.RootElement.TryGetProperty("canonicalRecommendations", out var emptyRecommendations));
        Assert.Equal(0, emptyRecommendations.GetArrayLength());
        Assert.True(emptyDocument.RootElement.TryGetProperty("canonicalActionPlan", out var emptyActions));
        Assert.Equal(0, emptyActions.GetArrayLength());
        Assert.True(emptyDocument.RootElement.TryGetProperty("policyBlockedRecommendations", out var emptyBlocked));
        Assert.Equal(0, emptyBlocked.GetArrayLength());
    }

    [Fact]
    public void Action_plan_json_preserves_finding_recommendation_and_evidence_links()
    {
        var response = new ReportResponseDto();
        response.CanonicalActionPlan.Add(new ReportActionPlanItemDto
        {
            Id = "action.review",
            FindingId = "finding.resolution",
            RecommendationId = "recommendation.resolution",
            RecommendedAction = "Examiner les dossiers qui contribuent au P90.",
            Objective = "Comprendre les durées élevées à partir des cas contributeurs.",
            EvidenceIds = ["evidence.resolution"],
            SourceRecommendationIds = ["recommendation.resolution"],
            ActionPlanState = "HUMAN_REVIEW"
        });

        var json = JsonSerializer.Serialize(
            response,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var document = JsonDocument.Parse(json);
        var item = Assert.Single(document.RootElement.GetProperty("canonicalActionPlan").EnumerateArray());

        Assert.Equal("finding.resolution", item.GetProperty("findingId").GetString());
        Assert.Equal("recommendation.resolution", item.GetProperty("recommendationId").GetString());
        Assert.Equal("evidence.resolution", item.GetProperty("evidenceIds")[0].GetString());
        Assert.Equal("recommendation.resolution", item.GetProperty("sourceRecommendationIds")[0].GetString());
    }

    [Fact]
    public void Predictive_sla_json_default_matches_predicted_verdict_risk_count()
    {
        var json = JsonSerializer.Serialize(
            new ReportPredictiveSlaDto(),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        using var document = JsonDocument.Parse(json);

        Assert.Equal(
            "SLA_PREDICTED_VERDICT_TRUE",
            document.RootElement.GetProperty("riskDefinition").GetString());
    }

    [Fact]
    public void PredictiveAggregatesAreDerivedAndRetainPrimitiveSources()
    {
        var result = new ReportPredictiveAggregationResult
        {
            PredictiveAsOf = new DateTime(2026, 1, 15),
            SlaRiskCount = 1,
            SatisfactionPredictedScoreTotal = 2.5,
            SatisfactionUnfavorableCount = 1,
            Snapshots =
            [
                new ReportPredictionSnapshot
                {
                    TicketId = 10,
                    SlaProbability = 0.8f,
                    SlaPredictedBreach = true,
                    SatisfactionScore = 2.5f
                }
            ]
        };

        var facts = new ReportPredictiveAggregationFactAdapter().Adapt(result);

        var riskCount = Assert.Single(facts, fact => fact.Id == "report.sla-risk-count");
        var riskRate = Assert.Single(facts, fact => fact.Id == "report.sla-risk-rate");
        var scoreTotal = Assert.Single(facts, fact => fact.Id == "report.satisfaction-predicted-score-total");

        Assert.Equal(DataNature.Derived, riskCount.DataNature);
        Assert.Equal(DataNature.Derived, riskRate.DataNature);
        Assert.Equal(DataNature.Derived, scoreTotal.DataNature);
        Assert.Contains("ticket.10.sla-predicted-breach", riskCount.Provenance.SourceFactIds);
        Assert.Contains("ticket.10.satisfaction-prediction", scoreTotal.Provenance.SourceFactIds);
        Assert.All(new[] { riskCount, riskRate, scoreTotal }, fact =>
        {
            Assert.NotEmpty(fact.Provenance.TraceId);
            Assert.Null(fact.Provenance.DerivationRuleId);
            Assert.Null(fact.Provenance.DerivationRuleVersion);
            Assert.Equal(AvailabilityState.NotAvailable, fact.Availability);
        });
    }

    [Fact]
    public void Canonical_facts_with_missing_evidence_are_not_publishable()
    {
        var result = new ReportPredictiveAggregationResult
        {
            PredictiveAsOf = new DateTime(2026, 1, 15),
            SlaRiskCount = 1,
            Snapshots =
            [
                new ReportPredictionSnapshot
                {
                    TicketId = 10,
                    SlaProbability = 0.8f,
                    SlaPredictedBreach = true
                }
            ]
        };

        var fact = Assert.Single(
            new ReportPredictiveAggregationFactAdapter().Adapt(result),
            item => item.Id == "report.sla-risk-count");

        Assert.False(fact.Evidence.IsAvailable);
        Assert.Contains(
            NarrativeFactRules.Validate(fact),
            error => error.Contains("evidence", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Missing_ticket_level_sources_do_not_get_masked_by_summary_facts()
    {
        var source = new ReportDataContext
        {
            ReferenceTime = new DateTime(2026, 1, 15),
            RequestedFrom = null,
            RequestedTo = null,
            TotalTickets = 10,
            ActiveTickets = 6,
            ClosedTickets = 4,
            TicketsWithNotes = 2,
            ValidResolutionDurationCount = 4,
            CappedDurations = 0,
            AverageResolutionMinutes = 42,
            AverageSatisfaction = 4,
            ValidResolutionDurations = [42],
            Workload = []
        };

        var fact = Assert.Single(
            new ReportDataContextFactAdapter().Adapt(source),
            item => item.Id == "report.average-resolution-minutes");

        Assert.Equal(AvailabilityState.NotAvailable, fact.Availability);
        Assert.Null(fact.Value);
        Assert.Empty(fact.Provenance.SourceFactIds);
    }

    [Fact]
    public void Unknown_source_fact_is_rejected_when_validating_against_the_fact_set()
    {
        var fact = new NarrativeFact(
            "derived",
            1,
            DataNature.Derived,
            AvailabilityState.Available,
            "test",
            new Population("population", "Test"),
            new TemporalContext(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch),
            new Evidence("real-evidence", EvidenceStrength.Strong, ["source"]),
            new Provenance("trace", ["fake.source"], "REPORT_AVERAGE_RESOLUTION", "1.0"));

        var errors = NarrativeFactRules.Validate(fact, new HashSet<string>(["source"]));

        Assert.Contains(errors, error => error.Contains("Unknown source fact", StringComparison.Ordinal));
    }

    [Fact]
    public void Report_adapter_does_not_claim_an_unregistered_derivation_rule()
    {
        var source = new ReportDataContext
        {
            ReferenceTime = new DateTime(2026, 1, 15),
            RequestedFrom = null,
            RequestedTo = null,
            TotalTickets = 1,
            ActiveTickets = 0,
            ClosedTickets = 1,
            TicketsWithNotes = 1,
            ValidResolutionDurationCount = 1,
            CappedDurations = 0,
            AverageResolutionMinutes = 10,
            AverageSatisfaction = 4,
            ValidResolutionDurations = [10],
            Workload = []
        };

        var derivedFacts = new ReportDataContextFactAdapter()
            .Adapt(source)
            .Where(fact => fact.DataNature == DataNature.Derived);

        Assert.All(derivedFacts, fact =>
        {
            Assert.Null(fact.Provenance.DerivationRuleId);
            Assert.Equal(AvailabilityState.NotAvailable, fact.Availability);
        });
    }

    [Fact]
    public void Wildcard_source_is_not_a_concrete_fact_id()
    {
        var fact = new NarrativeFact(
            "derived",
            null,
            DataNature.Derived,
            AvailabilityState.NotAvailable,
            "test",
            new Population("population", "Test"),
            new TemporalContext(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch),
            new Evidence(null, EvidenceStrength.None, [], false),
            new Provenance("trace", ["ticket.*.sla-predicted-breach"]));

        var errors = NarrativeFactRules.Validate(
            fact,
            new HashSet<string>(["ticket.10.sla-predicted-breach"]));

        Assert.Contains(errors, error => error.Contains("Unknown source fact", StringComparison.Ordinal));
    }


    [Fact]
    public void ContractMappingsSupportReferenceAndNotApplicable()
    {
        Assert.Equal(DataNature.Reference, NarrativeContractMappings.ParseDataNature("REFERENCE"));
        Assert.Equal(AvailabilityState.NotApplicable, NarrativeContractMappings.ParseAvailability("NOT_APPLICABLE"));
    }
}
