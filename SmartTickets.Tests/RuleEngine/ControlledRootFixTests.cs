using SmartTickets.Core.Narrative;
using SmartTickets.Core.DTOs.Report;
using SmartTickets.Infrastructure.Services;
using SmartTickets.Infrastructure.RuleEngine;
using SmartTickets.Tests;

namespace SmartTickets.Tests.RuleEngine;

public sealed class ControlledRootFixTests
{
    [Fact]
    public void Open_policy_blocks_finding_without_blocking_fact_validation()
    {
        var fact = CreateFact();
        var finding = new FindingGate(new NarrativePolicyRegistry()).Evaluate(
            fact,
            "A candidate finding",
            ["BD-01"]);

        Assert.Empty(NarrativeFactRules.Validate(fact));
        Assert.Equal(NarrativePublicationStatus.NotAuthorized, finding.Status);
        Assert.StartsWith("POLICY_UNRESOLVED:", finding.Reason);
    }

    [Fact]
    public void Legacy_insight_without_rule_candidate_does_not_create_finding()
    {
        var result = new SmartTickets.Infrastructure.RuleEngine.RuleEngine(new RuleRegistry()).Execute(
            new Dictionary<string, NarrativeFact> { ["fact.1"] = CreateFact() },
            "trace.1");

        Assert.Empty(new ReportFindingGateService().Evaluate(result));
    }

    [Fact]
    public void Report_rule_catalog_is_empty_until_a_rule_is_approved()
    {
        var registry = new RuleRegistry();

        Assert.Empty(registry.Rules);
        Assert.Empty(new SmartTickets.Infrastructure.RuleEngine.RuleEngine(registry)
            .Execute(
                new Dictionary<string, NarrativeFact> { ["fact.1"] = CreateFact() },
                "trace.1")
            .FindingCandidates);
    }

    [Fact]
    public void Rule_candidate_is_published_descriptively_when_required_policy_is_open()
    {
        var fact = CreateFact();
        var result = ExecuteRule(fact, ["BD-01"]);

        var finding = Assert.Single(new ReportFindingGateService().Evaluate(result));

        Assert.Equal("PUBLISHED", finding.Status);
        Assert.Equal("DESCRIPTIVE_FACT_DEMONSTRATED", finding.StatusReason);
    }

    [Fact]
    public void Rule_candidate_is_published_when_required_policy_is_resolved()
    {
        var fact = CreateFact();
        var result = ExecuteRule(fact, ["POLICY-1"]);
        var finding = Assert.Single(new ReportFindingGateService(
            new NarrativePolicyRegistry([
                new NarrativePolicy("POLICY-1", PolicyStatus.Resolved, "Test policy resolved")
            ])).Evaluate(result));

        Assert.Equal("PUBLISHED", finding.Status);
        Assert.Equal(fact.Id, finding.SourceFactId);
    }

    [Fact]
    public void Unauthorized_finding_cannot_create_recommendation_or_action_plan()
    {
        var finding = new ReportFindingDto
        {
            Id = "FINDING_1",
            SourceFactId = "fact.1",
            Statement = "Blocked",
            Status = "NOT_AUTHORIZED",
            StatusReason = "POLICY_UNRESOLVED"
        };

        var recommendations = new ReportRecommendationService()
            .GenerateFromFindings([finding]);

        Assert.Empty(recommendations);
        Assert.Empty(new ReportActionPlanService()
            .BuildFromCanonicalRecommendations(recommendations));
    }

    [Fact]
    public void Authorized_sla_signal_generates_traceable_human_review_step()
    {
        var finding = new ReportFindingDto
        {
            Id = "FINDING_AUTHORIZED",
            SourceFactId = "fact.1",
            Statement = "The SLA risk exceeds the threshold.",
            FindingType = "CURRENT_SLA_RISK",
            SemanticCategory = "PREDICTIVE_SIGNAL",
            PopulationCount = 100,
            Numerator = 25,
            SecondaryCount = 2,
            Rate = 25d,
            Status = "PUBLISHED",
            StatusReason = "AUTHORIZED",
            RequiredPolicies = ["BD-01"],
            EvidenceIds = ["evidence.1"],
            DataNature = "DERIVED"
        };

        var recommendations = new ReportRecommendationService(NarrativePolicyTestRegistry.AllDecisionsResolved())
            .GenerateFromFindings([finding]);
        var actionPlan = new ReportActionPlanService().BuildFromCanonicalRecommendations(recommendations);

        var recommendation = Assert.Single(recommendations);
        Assert.Equal(finding.Id, recommendation.FindingId);
        Assert.Equal(ReportRecommendationDto.HumanReviewClass, recommendation.RecommendationClass);
        Assert.Empty(recommendation.Owner);
        Assert.Empty(recommendation.Horizon);
        Assert.False(string.IsNullOrWhiteSpace(recommendation.Evidence));
        Assert.False(string.IsNullOrWhiteSpace(recommendation.Objective));
        Assert.False(string.IsNullOrWhiteSpace(recommendation.Action));
        Assert.Empty(recommendation.MetricToMonitor);
        var action = Assert.Single(actionPlan);
        Assert.Equal(recommendation.Id, action.RecommendationId);
        Assert.Equal(finding.Id, action.FindingId);
        Assert.Equal(finding.EvidenceIds, action.EvidenceIds);
        Assert.Equal("MATERIAL_EXPOSURE", recommendation.State);
    }

    [Fact]
    public void Unsupported_finding_type_does_not_create_generic_recommendation()
    {
        var finding = new ReportFindingDto
        {
            Id = "FINDING_UNSUPPORTED",
            Statement = "An unclassified finding.",
            Status = "PUBLISHED",
            FindingType = "ANALYTIC_CUSTOM_UNREGISTERED",
            SemanticCategory = "MATERIAL_ANALYTICAL_FINDING",
            EvidenceIds = ["evidence.1"]
        };

        Assert.Empty(new ReportRecommendationService(NarrativePolicyTestRegistry.AllDecisionsResolved())
            .GenerateFromFindings([finding]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(8)]
    [InlineData(10)]
    public void Canonical_recommendations_and_action_plans_are_not_truncated(int count)
    {
        var findings = Enumerable.Range(1, count)
            .Select(index => new ReportFindingDto
            {
                Id = $"FINDING_{index}",
                SourceFactId = $"fact.{index}",
                Statement = $"Contract-backed finding {index}",
                FindingType = "CURRENT_SLA_RISK",
                SemanticCategory = "PREDICTIVE_SIGNAL",
                PopulationCount = 100,
                Numerator = 25,
                SecondaryCount = 2,
                Rate = 25d,
                Status = "PUBLISHED",
                StatusReason = "AUTHORIZED",
                EvidenceIds = [$"evidence.{index}"],
                DataNature = "DERIVED"
            })
            .ToList();

        var recommendations = new ReportRecommendationService(NarrativePolicyTestRegistry.AllDecisionsResolved())
            .GenerateFromFindings(findings);
        var actionPlans = new ReportActionPlanService().BuildFromCanonicalRecommendations(recommendations, findings);

        Assert.Equal(findings.Count, recommendations.Count);
        Assert.Equal(findings.Count, actionPlans.Count);
        Assert.Equal(findings.Select(finding => finding.Id), recommendations.Select(item => item.FindingId));
        Assert.All(recommendations, recommendation =>
            Assert.Equal(ReportRecommendationDto.HumanReviewClass, recommendation.RecommendationClass));
    }

    [Fact]
    public void Action_plan_rejects_recommendation_with_only_an_insight_id()
    {
        var recommendation = new ReportRecommendationDto
        {
            Id = "RECOMMENDATION_ORPHAN",
            InsightId = "insight.1",
            Status = "AVAILABLE",
            Action = "Action",
            Evidence = "Evidence"
        };

        Assert.Empty(new ReportActionPlanService()
            .Build(Array.Empty<ReportInsightDto>(), [recommendation]));
    }

    [Fact]
    public void Prediction_failure_is_not_converted_to_zero()
    {
        var finding = new FindingGate(new NarrativePolicyRegistry()).Evaluate(
            new NarrativeFact(
                "prediction",
                null,
                DataNature.Predicted,
                AvailabilityState.Failed,
                "model",
                new Population("predictive", "Predictive"),
                new TemporalContext(
                    DateTimeOffset.UnixEpoch,
                    DateTimeOffset.UnixEpoch,
                    DateTimeOffset.UnixEpoch),
                new Evidence("prediction-evidence", EvidenceStrength.None, []),
                new Provenance("trace", [])),
            "Prediction",
            []);

        Assert.Equal(NarrativePublicationStatus.Failed, finding.Status);
        Assert.NotEqual("0", finding.Statement);
    }

    [Fact]
    public void Published_finding_without_recommendation_rule_does_not_create_recommendation()
    {
        var finding = new ReportFindingDto
        {
            Id = "FINDING_1",
            SourceFactId = "fact.1",
            Statement = "Contract-backed finding",
            Status = "PUBLISHED"
        };

        Assert.Empty(new ReportRecommendationService().GenerateFromFindings([finding]));
    }

    [Fact]
    public void Canonical_recommendation_chain_generates_only_from_evidenced_findings()
    {
        var finding = new ReportFindingDto
        {
            Id = "FINDING_1",
            SourceFactId = "fact.1",
            Statement = "SLA risk requires attention",
            FindingType = "CURRENT_SLA_RISK",
            SemanticCategory = "PREDICTIVE_SIGNAL",
            PopulationCount = 100,
            Numerator = 25,
            SecondaryCount = 2,
            Rate = 25d,
            Status = "PUBLISHED",
            EvidenceIds = ["evidence.1"]
        };
        var insight = new ReportInsightDto
        {
            Id = "insight.1",
            Family = "PREDICTIVE",
            Type = "PREDICTIVE_SLA_RISK",
            Statement = finding.Statement,
            Status = "AVAILABLE",
            EvidenceIds = ["evidence.1"]
        };
        var service = new ReportRecommendationService(NarrativePolicyTestRegistry.AllDecisionsResolved());

        var recommendations = service.GenerateFromFindings([finding]);
        var linkedRecommendations = service.GenerateFromFindings([finding], [insight]);

        Assert.Single(recommendations);
        Assert.Single(linkedRecommendations);
        Assert.Equal(ReportRecommendationDto.HumanReviewClass, recommendations[0].RecommendationClass);
        Assert.Equal("FINDING_1", recommendations[0].FindingId);
        Assert.NotEmpty(recommendations[0].EvidenceIds);
        Assert.False(string.IsNullOrWhiteSpace(recommendations[0].Objective));
        Assert.False(string.IsNullOrWhiteSpace(recommendations[0].Action));
        Assert.Empty(recommendations[0].MetricToMonitor);
        Assert.Empty(service.Generate([insight]));

        var actions = new ReportActionPlanService().BuildFromCanonicalRecommendations(recommendations);
        var action = Assert.Single(actions);
        Assert.Equal(recommendations[0].Id, action.RecommendationId);
        Assert.Equal(finding.Id, action.FindingId);
        Assert.Equal(finding.EvidenceIds, action.EvidenceIds);
    }

    [Fact]
    public void Lineage_keeps_multiple_matched_insights_and_only_the_real_sla_alert()
    {
        var finding = new ReportFindingDto
        {
            Id = "FINDING_INSIGHT_PREDICTIVE_SLA_RISK_PRESENT",
            SourceFactId = "PREDICTIVE_SLA_RISK_PRESENT",
            Statement = "Risque SLA prédictif",
            FindingType = "CURRENT_SLA_RISK",
            SemanticCategory = "PREDICTIVE_SIGNAL",
            PopulationCount = 100,
            Numerator = 25,
            SecondaryCount = 20,
            Rate = 25d,
            FindingState = "MATERIAL_EXPOSURE",
            Status = "PUBLISHED",
            EvidenceIds = ["evidence.shared"]
        };
        var primaryInsight = new ReportInsightDto
        {
            Id = "PREDICTIVE_SLA_RISK_PRESENT",
            Family = "PREDICTIVE",
            Type = "PREDICTIVE_SLA_RISK",
            FindingType = "CURRENT_SLA_RISK",
            Statement = finding.Statement,
            Status = "AVAILABLE",
            EvidenceIds = ["evidence.shared"]
        };
        var secondaryInsight = new ReportInsightDto
        {
            Id = "PREDICTIVE_SLA_RISK_SECONDARY",
            Family = "PREDICTIVE",
            Type = "PREDICTIVE_SLA_RISK",
            FindingType = "CURRENT_SLA_RISK",
            Statement = finding.Statement,
            Status = "AVAILABLE",
            EvidenceIds = ["evidence.shared"]
        };
        var slaAlert = new ReportAlertDto
        {
            Id = "ALERT_PREDICTIVE_SLA_RISK",
            EvidenceIds = ["evidence.alert.sla"]
        };
        var unrelatedAlert = new ReportAlertDto
        {
            Id = "ALERT_PREDICTION_FAILURES",
            EvidenceIds = ["evidence.alert.failures"]
        };
        var service = new ReportRecommendationService(
            NarrativePolicyTestRegistry.AllDecisionsResolved());

        var recommendations = service.GenerateFromFindings(
            [finding],
            [primaryInsight, secondaryInsight],
            [slaAlert, unrelatedAlert]);

        Assert.Equal(2, recommendations.Count);
        Assert.All(recommendations, recommendation =>
            Assert.Equal(ReportRecommendationDto.HumanReviewClass, recommendation.RecommendationClass));
        Assert.All(recommendations, recommendation =>
        {
            Assert.Equal(finding.Id, recommendation.FindingId);
            Assert.Empty(recommendation.InsightId);
            Assert.Equal(
                ["PREDICTIVE_SLA_RISK_PRESENT", "PREDICTIVE_SLA_RISK_SECONDARY"],
                recommendation.SourceInsightIds);
            Assert.Equal(["ALERT_PREDICTIVE_SLA_RISK"], recommendation.SourceAlertIds);
            Assert.Equal(finding.EvidenceIds, recommendation.EvidenceIds);
        });

        var actions = new ReportActionPlanService()
            .BuildFromCanonicalRecommendations(recommendations, [finding]);
        Assert.Equal(recommendations.Count, actions.Count);
        Assert.Equal(
            recommendations.Select(recommendation => recommendation.Id),
            actions.Select(action => action.RecommendationId));
    }

    [Fact]
    public void Recommendation_lineage_has_no_insight_or_alert_for_unmatched_finding()
    {
        var finding = new ReportFindingDto
        {
            Id = "FINDING_UNMATCHED",
            SourceFactId = "fact.unmatched",
            Statement = "Aucun insight correspondant",
            FindingType = "ACTIVITY_BACKLOG_GAP",
            SemanticCategory = "MATERIAL_ANALYTICAL_FINDING",
            PopulationCount = 100,
            Numerator = 30,
            Rate = 30d,
            FindingState = "MATERIAL_BACKLOG",
            Status = "PUBLISHED",
            EvidenceIds = ["evidence.finding"]
        };
        var insight = new ReportInsightDto
        {
            Id = "PREDICTIVE_SLA_RISK_PRESENT",
            Family = "PREDICTIVE",
            Type = "PREDICTIVE_SLA_RISK",
            FindingType = "CURRENT_SLA_RISK",
            Statement = "Un insight totalement distinct",
            Status = "AVAILABLE",
            EvidenceIds = ["evidence.other"]
        };
        var alert = new ReportAlertDto
        {
            Id = "ALERT_PREDICTIVE_SLA_RISK",
            EvidenceIds = ["evidence.alert.sla"]
        };

        var recommendation = Assert.Single(
            new ReportRecommendationService(
                NarrativePolicyTestRegistry.AllDecisionsResolved())
            .GenerateFromFindings([finding], [insight], [alert]));

        Assert.Empty(recommendation.InsightId);
        Assert.Empty(recommendation.SourceInsightIds);
        Assert.Empty(recommendation.SourceAlertIds);
        Assert.Equal(finding.Id, recommendation.FindingId);
        Assert.Equal(finding.EvidenceIds, recommendation.EvidenceIds);
    }

    [Fact]
    public void Availability_insight_is_not_adapted_as_an_analytical_finding()
    {
        var insight = new ReportInsightDto
        {
            Id = "availability.1",
            Family = "ANALYTIC",
            Type = "DATA_QUALITY",
            Statement = "Les indicateurs sont disponibles.",
            Status = "AVAILABLE",
            EvidenceIds = ["evidence.1"]
        };

        Assert.Empty(new ReportFindingGateService().AdaptInsights([insight]));
    }

    [Theory]
    [InlineData("")]
    [InlineData("DATA_AVAILABILITY_NOTE")]
    [InlineData("MATERIAL_ANALYTICAL_FINDING")]
    public void Unregistered_analytical_type_is_rejected_even_with_a_material_category(string semanticCategory)
    {
        var insight = new ReportInsightDto
        {
            Id = "analytic.1",
            Family = "ANALYTIC",
            Type = "ANALYTIC_CUSTOM_VALIDATED_RESULT",
            Statement = "La variation observée est positive.",
            Status = "AVAILABLE",
            SemanticCategory = semanticCategory,
            FindingType = "CATEGORY_CONCENTRATION",
            EvidenceIds = ["evidence.1"]
        };

        Assert.Empty(new ReportFindingGateService().AdaptInsights([insight]));
    }

    [Fact]
    public void Known_analytical_type_is_adapted_with_its_policy_dependencies()
    {
        var insight = new ReportInsightDto
        {
            Id = "analytic.category",
            Family = "ANALYTIC",
            Type = "ANALYTIC_CONTRIBUTION",
            Statement = "La catégorie représente une part descriptive du volume.",
            Status = "AVAILABLE",
            SemanticCategory = "MATERIAL_ANALYTICAL_FINDING",
            FindingType = "CATEGORY_CONCENTRATION",
            FindingState = "MATERIAL_CONCENTRATION",
            PopulationCount = 100,
            Rate = 35,
            EvidenceIds = ["evidence.category"]
        };

        var finding = Assert.Single(new ReportFindingGateService().AdaptInsights([insight]));

        Assert.Contains("BD-01", finding.RequiredPolicies);
        Assert.Contains("BD-02", finding.RequiredPolicies);
        Assert.Contains("BD-05", finding.RequiredPolicies);
    }

    [Fact]
    public void Insufficient_category_insight_remains_descriptive_but_is_not_promoted()
    {
        var insight = new ReportInsightDto
        {
            Id = "analytic.category.insufficient",
            Family = "ANALYTIC",
            Type = "ANALYTIC_CONTRIBUTION",
            Statement = "La catégorie représente 31 % du volume observé.",
            Status = "AVAILABLE",
            SemanticCategory = "MATERIAL_ANALYTICAL_FINDING",
            FindingType = "CATEGORY_CONCENTRATION",
            FindingState = "INSUFFICIENT_DATA",
            PopulationCount = 29,
            Numerator = 9,
            Rate = 31,
            EvidenceIds = ["evidence.category.insufficient"]
        };

        var findings = new ReportFindingGateService().AdaptInsights([insight]);
        var recommendations = new ReportRecommendationService(NarrativePolicyTestRegistry.AllDecisionsResolved())
            .GenerateFromFindings(findings);
        var actionPlans = new ReportActionPlanService()
            .BuildFromCanonicalRecommendations(recommendations, findings);

        Assert.Empty(findings);
        Assert.Empty(recommendations);
        Assert.Empty(actionPlans);
        Assert.Equal("La catégorie représente 31 % du volume observé.", insight.Statement);
        Assert.Equal(29, insight.PopulationCount);
        Assert.Equal("INSUFFICIENT_DATA", insight.FindingState);
    }

    [Fact]
    public void Insufficient_finding_state_blocks_recommendation_even_with_resolved_policies()
    {
        var finding = new ReportFindingDto
        {
            Id = "finding.insufficient",
            Statement = "An evidenced finding with insufficient data.",
            Status = "PUBLISHED",
            State = "INSUFFICIENT_DATA",
            FindingState = "INSUFFICIENT_DATA",
            SemanticCategory = "MATERIAL_ANALYTICAL_FINDING",
            FindingType = "CATEGORY_CONCENTRATION",
            EvidenceIds = ["evidence.insufficient"]
        };
        var service = new ReportRecommendationService(NarrativePolicyTestRegistry.AllDecisionsResolved());

        var recommendations = service.GenerateFromFindings([finding]);

        Assert.Empty(recommendations);
        Assert.Empty(new ReportActionPlanService().BuildFromCanonicalRecommendations(recommendations, [finding]));
    }

    [Fact]
    public void Derived_fact_without_provenance_is_not_publishable()
    {
        var fact = new NarrativeFact(
            "derived.1",
            1,
            DataNature.Derived,
            AvailabilityState.Available,
            "test",
            new Population("population.1", "Test"),
            new TemporalContext(
                DateTimeOffset.UnixEpoch,
                DateTimeOffset.UnixEpoch,
                DateTimeOffset.UnixEpoch),
            new Evidence("evidence.1", EvidenceStrength.None, []),
            new Provenance("trace.1", []));

        Assert.NotEmpty(NarrativeFactRules.Validate(fact));
        Assert.Equal(
            NarrativePublicationStatus.NotAuthorized,
            new FindingGate(new NarrativePolicyRegistry()).Evaluate(fact, "Derived", []).Status);
    }

    [Fact]
    public void Predictive_aggregates_are_derived_and_primitives_are_predicted()
    {
        var result = new ReportPredictiveAggregationResult
        {
            PredictiveAsOf = DateTime.UtcNow,
            SlaRiskCount = 1,
            SatisfactionPredictedScoreTotal = 4,
            Snapshots =
            [
                new ReportPredictionSnapshot
                {
                    TicketId = 7,
                    SlaProbability = 0.8f,
                    SatisfactionScore = 4
                }
            ]
        };

        var facts = new ReportPredictiveAggregationFactAdapter().Adapt(result);

        Assert.Equal(DataNature.Derived, facts.Single(fact => fact.Id == "report.sla-risk-count").DataNature);
        Assert.Equal(
            DataNature.Derived,
            facts.Single(fact => fact.Id == "report.satisfaction-predicted-score-total").DataNature);
        Assert.Equal(DataNature.Predicted, facts.Single(fact => fact.Id == "ticket.7.sla-risk").DataNature);
        Assert.Equal(
            DataNature.Predicted,
            facts.Single(fact => fact.Id == "ticket.7.satisfaction-prediction").DataNature);
    }

    [Fact]
    public void Default_business_policies_remain_unresolved()
    {
        var registry = new NarrativePolicyRegistry();

        foreach (var policyId in Enumerable.Range(1, 11).Where(index => index != 9).Select(index => $"BD-{index:D2}"))
        {
            Assert.False(registry.IsPolicyResolved(policyId));
        }
    }

    [Fact]
    public void Finding_source_fact_id_is_a_real_fact_id()
    {
        var fact = CreateFact();
        var result = ExecuteRule(fact, []);
        var finding = Assert.Single(new ReportFindingGateService(
            new NarrativePolicyRegistry()).Evaluate(result));

        Assert.Equal(fact.Id, finding.SourceFactId);
        Assert.Contains(fact.Id, result.FindingCandidates.Select(candidate => candidate.Fact.Id));
    }

    private static NarrativeFact CreateFact() =>
        new(
            "fact.1",
            1,
            DataNature.Observed,
            AvailabilityState.Available,
            "source",
            new Population("tickets", "Tickets"),
            new TemporalContext(
                DateTimeOffset.UnixEpoch,
                DateTimeOffset.UnixEpoch,
                DateTimeOffset.UnixEpoch),
            new Evidence("evidence.1", EvidenceStrength.None, []),
            new Provenance("trace.1", []));

    private static RuleEngineResult ExecuteRule(
        NarrativeFact fact,
        IReadOnlyList<string> requiredPolicies)
    {
        var registry = new RuleRegistry();
        registry.Register(new CandidateRule(fact, requiredPolicies));
        return new SmartTickets.Infrastructure.RuleEngine.RuleEngine(registry).Execute(
            new Dictionary<string, NarrativeFact> { [fact.Id] = fact },
            "trace.1");
    }

    private sealed class CandidateRule(
        NarrativeFact fact,
        IReadOnlyList<string> requiredPolicies) : INarrativeRule
    {
        public RuleMetadata Metadata { get; } = new(
            new RuleId("TEST_FINDING_RULE"),
            new RuleVersion("1.0"),
            [],
            [fact.Id],
            [fact.Id],
            requiredPolicies);

        public RuleExecutionResult Evaluate(RuleExecutionContext context) =>
            new(
                Metadata.Id,
                Metadata.Version,
                RuleEvaluationStatus.Succeeded,
                [new RuleOutput(fact.Id, fact)],
                [],
                context.TraceId);

        public IReadOnlyList<RuleFindingCandidate> CreateFindingCandidates(
            RuleExecutionContext context,
            RuleExecutionResult result) =>
            [new RuleFindingCandidate(fact, "Contract-backed finding", Metadata.RequiredPolicies)];
    }
}
