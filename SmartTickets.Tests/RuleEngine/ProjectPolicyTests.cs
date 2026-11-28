using SmartTickets.Core.Narrative;
using SmartTickets.Core.DTOs.Report;
using SmartTickets.Infrastructure.Services;
using Microsoft.Extensions.DependencyInjection;
using SmartTickets.Tests;

namespace SmartTickets.Tests.RuleEngine;

public sealed class ProjectPolicyTests
{
    [Fact]
    public void V1_is_active_but_leaves_all_business_decisions_unresolved()
    {
        var registry = new ProjectPolicyRegistry();

        Assert.Equal("SmartTickets.ProjectPolicy", registry.Policy.Id);
        Assert.Equal("1.0", registry.Policy.Version);
        Assert.Equal("ACTIVE", registry.Policy.Status);
        Assert.Equal(10, registry.Policies.Count);
        Assert.All(registry.Policies, policy => Assert.Equal(PolicyStatus.Unresolved, policy.Status));
        Assert.All(
            Enumerable.Range(1, 11).Where(index => index != 9).Select(index => $"BD-{index:D2}"),
            policyId => Assert.False(registry.IsPolicyResolved(policyId)));
        Assert.Throws<KeyNotFoundException>(() => registry.IsPolicyResolved("BD-09"));
    }

    [Fact]
    public void Recommendation_service_default_keeps_review_available_without_operational_decisions()
    {
        var result = new ReportRecommendationService()
            .GenerateWithPolicyOutcomes([ReviewableFinding()], [], []);

        var recommendation = Assert.Single(result.Recommendations);
        Assert.Equal(ReportRecommendationDto.HumanReviewClass, recommendation.RecommendationClass);
        Assert.Empty(result.PolicyBlockedRecommendations);
    }

    [Fact]
    public void Dependency_injection_uses_the_unresolved_project_policy_registry()
    {
        var services = new ServiceCollection();
        services.AddScoped<INarrativePolicyRegistry, ProjectPolicyRegistry>();
        services.AddScoped<ReportRecommendationService>();

        using var provider = services.BuildServiceProvider();
        var registry = provider.GetRequiredService<INarrativePolicyRegistry>();
        var recommendationService = provider.GetRequiredService<ReportRecommendationService>();

        Assert.All(
            Enumerable.Range(1, 11).Where(index => index != 9).Select(index => $"BD-{index:D2}"),
            policyId => Assert.False(registry.IsPolicyResolved(policyId)));
        var recommendation = Assert.Single(recommendationService.GenerateFromFindings([EligibleFinding()]));
        Assert.Equal(ReportRecommendationDto.HumanReviewClass, recommendation.RecommendationClass);
    }

    [Fact]
    public void Human_review_is_available_without_resolving_its_finding_policies()
    {
        var finding = EligibleFinding(["BD-05"]);
        var result = new ReportRecommendationService()
            .GenerateWithPolicyOutcomes([finding], [], []);

        var recommendation = Assert.Single(result.Recommendations);
        Assert.Equal(ReportRecommendationDto.HumanReviewClass, recommendation.RecommendationClass);
        Assert.Empty(result.PolicyBlockedRecommendations);
        var action = Assert.Single(new ReportActionPlanService()
            .BuildFromCanonicalRecommendations(result.Recommendations, [finding]));
        Assert.Equal(recommendation.Id, action.RecommendationId);
        Assert.Equal(finding.Id, action.FindingId);
    }

    [Fact]
    public void Narrative_review_ignores_unresolved_operational_policies()
    {
        var registry = NarrativePolicyTestRegistry.WithUnresolvedDecisions(
            "BD-03",
            "BD-10",
            "BD-11",
            "BD-05");
        var service = new ReportRecommendationService(registry);
        var finding = ReviewableFinding(["BD-05"]);

        var result = service.GenerateWithPolicyOutcomes([finding], [], []);

        var recommendation = Assert.Single(result.Recommendations);
        Assert.Equal(ReportRecommendationDto.HumanReviewClass, recommendation.RecommendationClass);
        Assert.Empty(result.PolicyBlockedRecommendations);
    }

    [Fact]
    public void Human_review_is_not_blocked_when_bd03_bd10_and_bd11_are_unresolved()
    {
        var registry = NarrativePolicyTestRegistry.WithUnresolvedDecisions(
            "BD-03",
            "BD-10",
            "BD-11");
        var finding = EligibleFinding();

        var result = new ReportRecommendationService(registry)
            .GenerateWithPolicyOutcomes([finding], [], []);

        var recommendation = Assert.Single(result.Recommendations);
        Assert.Equal(ReportRecommendationDto.HumanReviewClass, recommendation.RecommendationClass);
        Assert.Empty(result.PolicyBlockedRecommendations);
        var action = Assert.Single(new ReportActionPlanService()
            .BuildFromCanonicalRecommendations(result.Recommendations, [finding]));
        Assert.Equal(recommendation.Id, action.RecommendationId);
        Assert.Equal(finding.Id, action.FindingId);
    }

    [Fact]
    public void Unresolved_operational_policy_does_not_block_a_human_review()
    {
        var service = new ReportRecommendationService(
            NarrativePolicyTestRegistry.WithUnresolvedDecisions("BD-05"));
        var finding = ReviewableFinding(["BD-05"]);
        var result = service.GenerateWithPolicyOutcomes([finding], [], []);

        var recommendation = Assert.Single(result.Recommendations);
        Assert.Equal(ReportRecommendationDto.HumanReviewClass, recommendation.RecommendationClass);
        Assert.Empty(result.PolicyBlockedRecommendations);
        Assert.Single(new ReportActionPlanService()
            .BuildFromCanonicalRecommendations(result.Recommendations, [finding]));
    }

    [Fact]
    public void Narrative_recommendations_remain_human_review_when_policies_are_resolved_or_unresolved()
    {
        var registry = NarrativePolicyTestRegistry.WithUnresolvedDecisions("BD-06");
        var service = new ReportRecommendationService(registry);
        var reviewFinding = ReviewableFinding(["BD-05"]);
        var resolutionFinding = new ReportFindingDto
        {
            Id = "finding.resolution",
            Statement = "Durées élevées à vérifier.",
            Status = "PUBLISHED",
            SemanticCategory = "MATERIAL_ANALYTICAL_FINDING",
            FindingType = "RESOLUTION_TAIL",
            FindingState = "SEVERE_TAIL",
            EvidenceIds = ["evidence.resolution"],
            RequiredPolicies = ["BD-06"],
            Rate = 2d,
            PopulationCount = 100
        };

        var result = service.GenerateWithPolicyOutcomes([reviewFinding, resolutionFinding], [], []);

        Assert.Equal(2, result.Recommendations.Count);
        Assert.All(result.Recommendations, recommendation =>
            Assert.Equal(ReportRecommendationDto.HumanReviewClass, recommendation.RecommendationClass));
        Assert.Empty(result.PolicyBlockedRecommendations);
        Assert.Equal(2, new ReportActionPlanService()
            .BuildFromCanonicalRecommendations(result.Recommendations, [reviewFinding, resolutionFinding]).Count);
    }

    [Fact]
    public void Human_review_with_resolved_policies_creates_traceable_review_step()
    {
        var finding = ReviewableFinding(["BD-05"]);
        var recommendations = new ReportRecommendationService(NarrativePolicyTestRegistry.AllDecisionsResolved())
            .GenerateFromFindings([finding]);
        var actions = new ReportActionPlanService()
            .BuildFromCanonicalRecommendations(recommendations, [finding]);

        var recommendation = Assert.Single(recommendations);
        var action = Assert.Single(actions);
        Assert.Equal(ReportRecommendationDto.HumanReviewClass, recommendation.RecommendationClass);
        Assert.Equal(recommendation.Id, action.RecommendationId);
        Assert.Equal(finding.Id, action.FindingId);
        Assert.Equal(finding.EvidenceIds, action.EvidenceIds);
    }

    [Fact]
    public void Evidence_and_supported_finding_type_are_required_even_when_policies_are_resolved()
    {
        var service = new ReportRecommendationService(NarrativePolicyTestRegistry.AllDecisionsResolved());

        Assert.Empty(service.GenerateFromFindings([EligibleFinding(includeEvidence: false)]));
        Assert.Empty(service.GenerateFromFindings([ReviewableFinding(findingType: "UNKNOWN_FINDING")]));
    }

    [Fact]
    public void Threshold_is_inclusive_by_default()
    {
        var result = ProjectPolicyThresholds.Evaluate(Fact(10), "BD-01", 10);

        Assert.Equal(ProjectPolicyEvaluationStatus.Resolved, result.Status);
        Assert.Equal("THRESHOLD_MET", result.Reason);
    }

    [Fact]
    public void Insufficient_data_is_not_coerced_to_a_decision()
    {
        var result = ProjectPolicyThresholds.Evaluate(
            Fact(null, AvailabilityState.InsufficientData),
            "BD-01",
            10);

        Assert.Equal(ProjectPolicyEvaluationStatus.InsufficientData, result.Status);
        Assert.Equal("INSUFFICIENT_DATA", result.Reason);
    }

    [Fact]
    public void Data_nature_and_provenance_are_checked_without_conversion()
    {
        var result = ProjectPolicyThresholds.Evaluate(
            Fact(10, dataNature: DataNature.Predicted),
            "BD-01",
            10,
            DataNature.Observed,
            requireProvenance: true);

        Assert.Equal(ProjectPolicyEvaluationStatus.NotAuthorized, result.Status);
        Assert.Equal("DATA_NATURE_MISMATCH", result.Reason);
    }

    [Fact]
    public void Derived_fact_without_lineage_is_not_authorized()
    {
        var result = ProjectPolicyThresholds.Evaluate(
            Fact(10, dataNature: DataNature.Derived),
            "BD-01",
            10,
            DataNature.Derived,
            requireProvenance: true);

        Assert.Equal(ProjectPolicyEvaluationStatus.NotAuthorized, result.Status);
        Assert.Equal("PROVENANCE_REQUIRED", result.Reason);
    }

    private static NarrativeFact Fact(
        object? value,
        AvailabilityState availability = AvailabilityState.Available,
        DataNature dataNature = DataNature.Observed) =>
        new(
            "policy.fact",
            value,
            dataNature,
            availability,
            "test",
            new Population("test", "Test"),
            new TemporalContext(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch),
            new Evidence("evidence", EvidenceStrength.Strong, []),
            new Provenance("trace", dataNature == DataNature.Derived ? ["source"] : []));

    private static ReportFindingDto EligibleFinding(
        IReadOnlyList<string>? requiredPolicies = null,
        bool includeEvidence = true) =>
        new()
        {
            Id = "finding.policy-test",
            Statement = "A supported finding.",
            Status = "PUBLISHED",
            SemanticCategory = "MATERIAL_ANALYTICAL_FINDING",
            FindingType = "RESOLUTION_TAIL",
            FindingState = "MATERIAL_TAIL",
            RequiredPolicies = requiredPolicies?.ToList() ?? [],
            EvidenceIds = includeEvidence ? ["evidence.policy-test"] : [],
            Rate = 25d,
            PopulationCount = 100
        };

    private static ReportFindingDto ReviewableFinding(
        IReadOnlyList<string>? requiredPolicies = null,
        string findingType = "RESOLUTION_TAIL") =>
        new()
        {
            Id = "finding.resolution-operation",
            Statement = "Les durées de résolution sont à examiner.",
            Status = "PUBLISHED",
            SemanticCategory = "MATERIAL_ANALYTICAL_FINDING",
            FindingType = findingType,
            FindingState = "SEVERE_TAIL",
            PopulationCount = 100,
            Rate = 60d,
            RequiredPolicies = requiredPolicies?.ToList() ?? ["BD-06"],
            EvidenceIds = ["evidence.resolution-operation"]
        };
}
