using SmartTickets.Core.DTOs.Report;
using SmartTickets.Infrastructure.Services;
using SmartTickets.Tests;

namespace SmartTickets.Tests.Report;

public sealed class NarrativeScenarioAcceptanceTests
{
    public static IEnumerable<object[]> Scenarios() =>
        Enum.GetValues<ScenarioId>().Select(id => new object[] { id });

    [Theory]
    [MemberData(nameof(Scenarios))]
    public void S0_to_S16_execute_the_canonical_lineage_without_orphans(ScenarioId scenario)
    {
        var result = Execute(scenario);
        var reviewRecommendations = result.Recommendations
            .Where(recommendation => recommendation.RecommendationClass == ReportRecommendationDto.HumanReviewClass)
            .ToList();

        Assert.Equal(reviewRecommendations.Count, result.ActionPlans.Count);
        Assert.All(result.Recommendations, recommendation =>
            Assert.Contains(result.Findings, finding => finding.Id == recommendation.FindingId));
        Assert.All(result.ActionPlans, action =>
        {
            Assert.Contains(result.Findings, finding => finding.Id == action.FindingId);
            Assert.Contains(reviewRecommendations, recommendation =>
                recommendation.Id == action.RecommendationId &&
                recommendation.FindingId == action.FindingId);
            Assert.Equal(action.RecommendationId, Assert.Single(action.SourceRecommendationIds));
            Assert.All(action.EvidenceIds, evidenceId =>
                Assert.Contains(result.Findings.Single(finding => finding.Id == action.FindingId).EvidenceIds,
                    id => id == evidenceId));
        });
        Assert.All(result.ActionPlans, action => Assert.NotEmpty(action.EvidenceIds));
        Assert.All(result.Blocks, block =>
        {
            Assert.Contains(block.DataNature, new[] { "OBSERVED", "DERIVED", "PREDICTED", "NORMATIVE" });
            if (block.DataNature == "PREDICTED")
                Assert.Contains("prédict", block.RenderedText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("undefined", block.RenderedText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("EvidenceIds", block.RenderedText, StringComparison.Ordinal);
            Assert.DoesNotContain("FindingType", block.RenderedText, StringComparison.Ordinal);
            Assert.DoesNotContain("RecommendationState", block.RenderedText, StringComparison.Ordinal);
            Assert.DoesNotContain("ActionPlanState", block.RenderedText, StringComparison.Ordinal);
            Assert.DoesNotContain("Population :", block.RenderedText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Comparaison :", block.RenderedText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Comparaison Comparaison", block.RenderedText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("  ", block.RenderedText, StringComparison.Ordinal);
        });
        Assert.Equal(result.Blocks.Count, result.Blocks.Select(block => block.BlockId).Distinct().Count());
        Assert.DoesNotContain(result.Blocks, block => string.IsNullOrWhiteSpace(block.RenderedText) &&
                                                       block.Status is "AVAILABLE" or "PARTIAL");
        Assert.All(result.Findings.Where(finding => finding.Status is "AVAILABLE" or "PUBLISHED"),
            finding => Assert.NotEmpty(finding.EvidenceIds));
    }

    [Fact]
    public void State_pairs_change_semantics_structure_and_operational_wording()
    {
        AssertPair(ScenarioId.S6_CURRENT_SLA_MATERIAL_EXPOSURE, ScenarioId.S7_CURRENT_SLA_CRITICAL_DOMINANT);
        AssertPair(ScenarioId.S9_HISTORICAL_SLA_DEGRADED, ScenarioId.S10_HISTORICAL_SLA_SEVERELY_DEGRADED);
        AssertPair(ScenarioId.S11_RESOLUTION_MATERIAL_TAIL, ScenarioId.S12_RESOLUTION_SEVERE_TAIL);
        AssertPair(ScenarioId.S13_MULTIPLE_FINDINGS, ScenarioId.S14_ALL_DECISION_DOMAINS);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(8)]
    [InlineData(10)]
    public void Eligible_review_findings_create_linked_review_steps(int count)
    {
        var findings = Enumerable.Range(0, count)
            .Select(index => Finding($"finding.{index}", "ACTIVITY_BACKLOG_GAP", "MATERIAL_BACKLOG"))
            .ToList();
        var recommendations = AuthorizedRecommendationService().GenerateFromFindings(findings);
        var actions = new ReportActionPlanService().BuildFromCanonicalRecommendations(recommendations, findings);

        Assert.Equal(count, recommendations.Count);
        Assert.Equal(count, actions.Count);
        Assert.All(recommendations, recommendation =>
            Assert.Equal(ReportRecommendationDto.HumanReviewClass, recommendation.RecommendationClass));
        Assert.All(actions, action =>
        {
            Assert.Equal("HUMAN_REVIEW", action.ActionPlanState);
            Assert.Contains(findings, finding => finding.Id == action.FindingId);
        });
    }

    [Theory]
    [InlineData(30, 59, "MATERIAL_EXPOSURE")]
    [InlineData(40, 59, "HIGH_EXPOSURE")]
    [InlineData(40, 60, "CRITICAL_DOMINANT")]
    public void Current_sla_risk_selects_one_expected_state_without_suppressing_other_states(
        double rate,
        int criticalShare,
        string expectedState)
    {
        var finding = new ReportFindingDto
        {
            Id = "finding.current-sla",
            Statement = "Current SLA risk",
            Status = "PUBLISHED",
            FindingType = "CURRENT_SLA_RISK",
            DataNature = "PREDICTED",
            SemanticCategory = "PREDICTIVE_SIGNAL",
            EvidenceIds = ["evidence.current-sla"],
            Rate = rate,
            Numerator = 100,
            SecondaryCount = criticalShare,
            FindingState = "MATERIAL_EXPOSURE"
        };

        var recommendations = AuthorizedRecommendationService().GenerateFromFindings([finding]);
        var actions = new ReportActionPlanService().BuildFromFindings([finding], recommendations);

        var recommendation = Assert.Single(recommendations);
        Assert.Equal(expectedState, recommendation.RecommendationState);
        Assert.Equal(ReportRecommendationDto.HumanReviewClass, recommendation.RecommendationClass);
        Assert.Contains(finding.Id, recommendation.Id, StringComparison.Ordinal);
        Assert.Contains(recommendation.RecommendationState, recommendation.Id, StringComparison.Ordinal);
        Assert.Equal(finding.Id, recommendation.FindingId);
        var action = Assert.Single(actions);
        Assert.Equal(recommendation.Id, action.RecommendationId);
        Assert.Equal(recommendation.Action, action.RecommendedAction);
        Assert.Equal(recommendation.Objective, action.Objective);

        if (expectedState == "CRITICAL_DOMINANT")
            Assert.Contains("classées Critique", action.RecommendedAction, StringComparison.Ordinal);

        Assert.Empty(action.Owner);
        Assert.Empty(action.Horizon);
        Assert.DoesNotContain("corrective", action.RecommendedAction, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Current_sla_risk_keeps_material_high_and_critical_findings_together()
    {
        var findings = new[]
        {
            CurrentSlaFinding(rate: 30, criticalShare: 59, state: "MATERIAL_EXPOSURE", id: "finding.material"),
            CurrentSlaFinding(rate: 40, criticalShare: 59, state: "MATERIAL_EXPOSURE", id: "finding.high"),
            CurrentSlaFinding(rate: 40, criticalShare: 60, state: "MATERIAL_EXPOSURE", id: "finding.critical")
        };

        var recommendations = AuthorizedRecommendationService().GenerateFromFindings(findings);

        Assert.Equal(3, recommendations.Count);
        Assert.Equal(
            new[] { "CRITICAL_DOMINANT", "HIGH_EXPOSURE", "MATERIAL_EXPOSURE" },
            recommendations.Select(recommendation => recommendation.RecommendationState)
                .OrderBy(state => state, StringComparer.Ordinal));
        Assert.Equal(
            findings.Select(finding => finding.Id).OrderBy(id => id, StringComparer.Ordinal),
            recommendations.Select(recommendation => recommendation.FindingId)
                .OrderBy(id => id, StringComparer.Ordinal));
        Assert.All(recommendations, recommendation =>
            Assert.Equal(ReportRecommendationDto.HumanReviewClass, recommendation.RecommendationClass));
    }

    [Fact]
    public void Current_sla_risk_emits_one_high_exposure_recommendation_at_forty_percent()
    {
        var finding = CurrentSlaFinding(rate: 40, criticalShare: 20, state: "MATERIAL_EXPOSURE");

        var recommendations = AuthorizedRecommendationService().GenerateFromFindings([finding]);
        var actions = new ReportActionPlanService().BuildFromCanonicalRecommendations(recommendations, [finding]);

        var recommendation = Assert.Single(recommendations);
        Assert.Equal("HIGH_EXPOSURE", recommendation.RecommendationState);
        Assert.Equal(ReportRecommendationDto.HumanReviewClass, recommendation.RecommendationClass);
        Assert.Single(actions);
    }

    [Theory]
    [InlineData(59, 1)]
    [InlineData(60, 1)]
    public void Critical_sla_share_boundary_keeps_the_existing_review_classification(
        int criticalShare,
        int expectedRecommendationCount)
    {
        var finding = CurrentSlaFinding(rate: 25, criticalShare: criticalShare, state: "MATERIAL_EXPOSURE");

        var recommendations = AuthorizedRecommendationService().GenerateFromFindings([finding]);

        Assert.Equal(expectedRecommendationCount, recommendations.Count);
        Assert.All(recommendations, recommendation =>
            Assert.Equal(ReportRecommendationDto.HumanReviewClass, recommendation.RecommendationClass));
    }

    [Fact]
    public void Current_sla_risk_emits_no_recommendations_below_material_threshold()
    {
        var finding = CurrentSlaFinding(rate: 19, criticalShare: 80, state: "CRITICAL_DOMINANT");

        var recommendations = AuthorizedRecommendationService().GenerateFromFindings([finding]);
        var actions = new ReportActionPlanService().BuildFromCanonicalRecommendations(recommendations, [finding]);

        Assert.Empty(recommendations);
        Assert.Empty(actions);
    }

    [Fact]
    public void Predicted_review_plan_has_no_invented_priority_owner_or_horizon()
    {
        var finding = new ReportFindingDto
        {
            Id = "finding.predicted-satisfaction",
            Statement = "Signal de satisfaction prédite",
            Status = "PUBLISHED",
            FindingType = "CURRENT_SLA_RISK",
            DataNature = "PREDICTED",
            SemanticCategory = "PREDICTIVE_SIGNAL",
            EvidenceIds = ["evidence.predicted-satisfaction"],
            Rate = 25,
            Numerator = 25,
            SecondaryCount = 5,
            PopulationCount = 100,
            FindingState = "MATERIAL_EXPOSURE"
        };

        var recommendation = Assert.Single(AuthorizedRecommendationService().GenerateFromFindings([finding]));
        var action = Assert.Single(new ReportActionPlanService()
            .BuildFromCanonicalRecommendations([recommendation], [finding]));

        Assert.NotEqual("HIGH", recommendation.Priority);
        Assert.Equal(ReportRecommendationDto.HumanReviewClass, recommendation.RecommendationClass);
        Assert.Equal(finding.Id, action.FindingId);
        Assert.Equal(recommendation.Id, action.RecommendationId);
        Assert.Equal(finding.EvidenceIds, action.EvidenceIds);
        Assert.Equal(string.Empty, action.Priority);
        Assert.Equal(string.Empty, action.Owner);
        Assert.Equal(string.Empty, action.Horizon);
        Assert.True(string.IsNullOrWhiteSpace(recommendation.Owner));
        Assert.True(string.IsNullOrWhiteSpace(recommendation.Horizon));
        Assert.True(recommendation.Action.Contains("examiner", StringComparison.OrdinalIgnoreCase)
            || recommendation.Action.Contains("vérifier", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("corrective", recommendation.Action, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Unresolved_business_policies_do_not_remove_a_valid_resolution_finding_or_review()
    {
        var insight = new ReportInsightDto
        {
            Id = "ANALYTIC_RESOLUTION_OBSERVED",
            Family = "ANALYTIC",
            Type = "ANALYTIC_RESOLUTION",
            Title = "Résolution observée",
            Statement = "Le P90 dépasse la médiane parmi 48 durées valides.",
            Evidence = "ValidDurationCount=48; MedianMinutes=40; P90Minutes=72.",
            Status = "AVAILABLE",
            DataNature = "DERIVED",
            SemanticCategory = "MATERIAL_ANALYTICAL_FINDING",
            FindingType = "RESOLUTION_TAIL",
            FindingState = "MATERIAL_TAIL",
            PopulationCount = 48,
            Numerator = 48,
            Rate = 1.8,
            EvidenceIds = ["evidence.resolution"]
        };
        var findings = new ReportFindingGateService().AdaptInsights([insight]);
        var generated = new ReportRecommendationService().GenerateWithPolicyOutcomes(
            findings,
            [insight],
            [],
            Metadata(new DateTime(2026, 9, 1), new DateTime(2026, 10, 1)));

        var finding = Assert.Single(findings);
        var recommendation = Assert.Single(generated.Recommendations);
        Assert.Equal("AVAILABLE", finding.Status);
        Assert.Equal(ReportRecommendationDto.HumanReviewClass, recommendation.RecommendationClass);
        Assert.Equal(finding.Id, recommendation.FindingId);
        Assert.Equal(finding.EvidenceIds, recommendation.EvidenceIds);
        Assert.Empty(generated.PolicyBlockedRecommendations);
        Assert.DoesNotContain("AverageMinutes=", recommendation.Evidence, StringComparison.Ordinal);
        Assert.DoesNotContain("MedianMinutes=", recommendation.Evidence, StringComparison.Ordinal);
        Assert.DoesNotContain("evidence.resolution", recommendation.Action, StringComparison.Ordinal);
    }

    [Fact]
    public void Operational_recommendations_are_not_reclassified_as_human_review_plan_steps()
    {
        var operationalRecommendation = new ReportRecommendationDto
        {
            Id = "recommendation.operational",
            FindingId = "finding.resolution",
            RecommendationClass = ReportRecommendationDto.OperationalClass,
            Action = "Définir une action corrective.",
            Objective = "Réduire le délai.",
            EvidenceIds = ["evidence.resolution"],
            Status = "AVAILABLE"
        };

        Assert.Empty(new ReportActionPlanService()
            .BuildFromCanonicalRecommendations([operationalRecommendation]));
        Assert.Equal(
            ReportRecommendationDto.OperationalClass,
            operationalRecommendation.RecommendationClass);
    }

    [Fact]
    public void Different_findings_and_periods_produce_distinct_contextual_review_text()
    {
        var resolution = Finding("resolution", "RESOLUTION_TAIL", "MATERIAL_TAIL");
        resolution = new ReportFindingDto
        {
            Id = resolution.Id,
            SourceFactId = resolution.SourceFactId,
            Statement = "Le P90 atteint 72 minutes pour 48 durées valides.",
            Status = "PUBLISHED",
            FindingType = resolution.FindingType,
            DataNature = resolution.DataNature,
            SemanticCategory = resolution.SemanticCategory,
            EvidenceIds = ["evidence.resolution"],
            FindingState = resolution.FindingState,
            PopulationCount = 48,
            Numerator = 48,
            Rate = 1.8,
            Interpretation = "La queue supérieure est plus longue que le niveau central."
        };
        var historicalSla = new ReportFindingDto
        {
            Id = "finding.historical-sla",
            Statement = "Une dégradation SLA est observée sur la période.",
            Status = "PUBLISHED",
            FindingType = "HISTORICAL_SLA_DEGRADATION",
            DataNature = "DERIVED",
            SemanticCategory = "MATERIAL_ANALYTICAL_FINDING",
            EvidenceIds = ["evidence.historical-sla"],
            FindingState = "DEGRADED_COMPLIANCE",
            PopulationCount = 100,
            Numerator = 20,
            Rate = 80,
            Interpretation = "La conformité historique est inférieure au niveau attendu."
        };
        var service = new ReportRecommendationService(NarrativePolicyTestRegistry.AllDecisionsResolved());
        var september = service.GenerateWithPolicyOutcomes(
            [resolution],
            [],
            [],
            Metadata(new DateTime(2026, 9, 1), new DateTime(2026, 10, 1))).Recommendations.Single();
        var october = service.GenerateWithPolicyOutcomes(
            [historicalSla],
            [],
            [],
            Metadata(new DateTime(2026, 10, 1), new DateTime(2026, 11, 1))).Recommendations.Single();

        Assert.NotEqual(september.Action, october.Action);
        Assert.Contains("résolution", september.Action, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("P90", september.Action, StringComparison.Ordinal);
        Assert.DoesNotContain("72 minutes", september.Action, StringComparison.Ordinal);
        Assert.Contains("historique", october.Action, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void No_supported_finding_means_no_review_recommendation_or_action_plan()
    {
        var finding = Finding("unknown", "UNSUPPORTED_FINDING", "MATERIAL");

        var recommendations = AuthorizedRecommendationService().GenerateFromFindings([finding]);
        var actions = new ReportActionPlanService().BuildFromCanonicalRecommendations(recommendations, [finding]);

        Assert.Empty(recommendations);
        Assert.Empty(actions);
    }

    [Fact]
    public void Critical_sla_detail_must_not_claim_priority_review_when_critical_count_is_zero()
    {
        var template = new NarrativeTemplateCatalog().Get("CURRENT_SLA_DETAIL");
        var text = new NarrativeClauseComposer().Compose(template, new Dictionary<string, string>
        {
            ["eligible"] = "100",
            ["succeeded"] = "100",
            ["risk"] = "25",
            ["rate"] = "25",
            ["critical"] = "0",
            ["criticalRisk"] = "0",
            ["high"] = "25",
            ["coverage"] = "100",
            ["failures"] = "0"
        });

        Assert.DoesNotContain("revue prioritaire", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("0", text);
    }

    [Fact]
    public void Critical_sla_detail_must_not_claim_priority_review_below_critical_share_gate()
    {
        var template = new NarrativeTemplateCatalog().Get("CURRENT_SLA_DETAIL");
        var text = new NarrativeClauseComposer().Compose(template, new Dictionary<string, string>
        {
            ["eligible"] = "100",
            ["succeeded"] = "100",
            ["risk"] = "25",
            ["rate"] = "25",
            ["critical"] = "10",
            ["criticalRisk"] = "10",
            ["high"] = "15",
            ["coverage"] = "100",
            ["failures"] = "0"
        });

        Assert.DoesNotContain("revue prioritaire", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("10", text);
    }

    [Theory]
    [InlineData(14)]
    [InlineData(15)]
    [InlineData(16)]
    public void Critical_sla_detail_does_not_publish_an_unapproved_ratio_threshold(int criticalRisk)
    {
        var template = new NarrativeTemplateCatalog().Get("CURRENT_SLA_DETAIL");
        var text = new NarrativeClauseComposer().Compose(template, new Dictionary<string, string>
        {
            ["eligible"] = "100",
            ["succeeded"] = "100",
            ["risk"] = "25",
            ["rate"] = "25",
            ["critical"] = "40",
            ["criticalRisk"] = criticalRisk.ToString(),
            ["high"] = "20",
            ["coverage"] = "100",
            ["failures"] = "0"
        });

        Assert.DoesNotContain("seuil de code de 60 %", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("seuil de gravité", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Insight_only_never_creates_a_canonical_action_plan()
    {
        var insight = new ReportInsightDto
        {
            Id = "insight.only",
            Family = "ANALYTIC",
            Type = "ANALYTIC_CUSTOM_ACTIVITY",
            Statement = "Constat sans finding canonique",
            Status = "AVAILABLE",
            SemanticCategory = "MATERIAL_ANALYTICAL_FINDING",
            FindingType = "ACTIVITY_BACKLOG_GAP",
            EvidenceIds = ["evidence.insight-only"]
        };

        var recommendations = new ReportRecommendationService().Generate(insight.Yield().ToList());
        var actions = new ReportActionPlanService().Build(insight.Yield().ToList(), recommendations);

        Assert.Empty(recommendations);
        Assert.Empty(actions);
    }

    [Theory]
    [MemberData(nameof(Scenarios))]
    public void Clause_trace_is_deterministic_and_has_no_empty_or_duplicate_clauses(ScenarioId scenario)
    {
        var first = Trace(scenario);
        var second = Trace(scenario);

        Assert.Equal(
            first.Select(trace => $"{trace.Scenario}|{trace.SectionId}|{trace.ParagraphId}|{string.Join(",", trace.OrderedClauseIds)}|{string.Join(",", trace.ClauseFamilies)}|{trace.SemanticState}|{trace.DataNature}|{string.Join(",", trace.EvidenceIds)}|{string.Join(" ", trace.RenderedClauses)}"),
            second.Select(trace => $"{trace.Scenario}|{trace.SectionId}|{trace.ParagraphId}|{string.Join(",", trace.OrderedClauseIds)}|{string.Join(",", trace.ClauseFamilies)}|{trace.SemanticState}|{trace.DataNature}|{string.Join(",", trace.EvidenceIds)}|{string.Join(" ", trace.RenderedClauses)}"));
        Assert.All(first, paragraph =>
        {
            Assert.NotEmpty(paragraph.OrderedClauseIds);
            Assert.Equal(paragraph.OrderedClauseIds.Count, paragraph.OrderedClauseIds.Distinct().Count());
            Assert.Equal(paragraph.ClauseFamilies.Count, paragraph.OrderedClauseIds.Count);
            Assert.Equal(paragraph.EvidenceIds, paragraph.EvidenceIds.Distinct(StringComparer.Ordinal).ToList());
            if (paragraph.DataNature == "PREDICTED")
                Assert.Contains("PREDICTIVE_CAVEAT", paragraph.ClauseFamilies);
            else
                Assert.DoesNotContain("PREDICTIVE_CAVEAT", paragraph.ClauseFamilies);
            Assert.All(paragraph.RenderedClauses, clause => Assert.False(string.IsNullOrWhiteSpace(clause)));
        });
    }

    [Theory]
    [MemberData(nameof(Scenarios))]
    public void Semantic_duplicate_and_fragment_gates_pass_for_each_scenario(ScenarioId scenario)
    {
        var result = Execute(scenario);
        foreach (var block in result.Blocks.Where(block => !string.IsNullOrWhiteSpace(block.RenderedText)))
        {
            var normalizedTexts = Sentences(block.RenderedText).Select(NormalizeSentence).ToList();
            Assert.True(
                normalizedTexts.Count == normalizedTexts.Distinct(StringComparer.Ordinal).Count(),
                $"{block.SectionId}/{block.BlockId}: {string.Join(" | ", normalizedTexts.GroupBy(text => text).Where(group => group.Count() > 1).Select(group => group.Key))}");
        }

        var duplicateBlocks = result.Blocks
            .Where(block => !string.IsNullOrWhiteSpace(block.RenderedText))
            .GroupBy(block => $"{block.SectionId}|{NormalizeSentence(block.RenderedText)}")
            .Where(group => group.Count() > 1);
        Assert.Empty(duplicateBlocks);
        Assert.All(result.Blocks.Where(block => block.Status is "AVAILABLE" or "PARTIAL"), block =>
        {
            var text = block.RenderedText.Trim();
            Assert.Contains(text, block.RenderedText, StringComparison.Ordinal);
            Assert.DoesNotContain("..", text, StringComparison.Ordinal);
            Assert.DoesNotContain("::", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Current reporting cycle", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Nature:", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Statut:", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Source:", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Responsable:", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Horizon:", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch(@"(?i)^\s*(Population|Comparaison|Interprétation|Limitation|Evidence|Nature|Statut|Indicateur|Source|Responsable|Horizon)\s*:", text);
            Assert.DoesNotMatch(@"(?i)^\s*(PREDICTED|OBSERVED|DERIVED|NON_AUTHORIZED|NOT_AVAILABLE|INSUFFICIENT_DATA)\s*$", text);
            Assert.DoesNotMatch(@"(?i)(Population|Comparaison|Interprétation|Limitation)\s+\1", text);
            Assert.Contains(text.Split(' ', StringSplitOptions.RemoveEmptyEntries), token =>
                token.EndsWith("e", StringComparison.OrdinalIgnoreCase) ||
                token.EndsWith("ent", StringComparison.OrdinalIgnoreCase) ||
                token.EndsWith("est", StringComparison.OrdinalIgnoreCase) ||
                token.EndsWith("sont", StringComparison.OrdinalIgnoreCase));
        });
    }

    private static void AssertPair(ScenarioId leftId, ScenarioId rightId)
    {
        var left = Execute(leftId);
        var right = Execute(rightId);

        Assert.NotEqual(left.Findings.Select(finding => finding.FindingState), right.Findings.Select(finding => finding.FindingState));
        Assert.NotEqual(left.Recommendations.Select(item => item.RecommendationState),
            right.Recommendations.Select(item => item.RecommendationState));
    }

    private static ScenarioResult Execute(ScenarioId scenario)
    {
        var candidateFindings = ScenarioFindings(scenario);
        var insights = candidateFindings.Select(ToInsight).ToList();
        var findings = new ReportFindingGateService().AdaptInsights(insights).ToList();
        var recommendations = AuthorizedRecommendationService().GenerateFromFindings(findings);
        var actions = new ReportActionPlanService().BuildFromCanonicalRecommendations(recommendations, findings);
        var context = Context(findings, recommendations, actions);
        var blocks = new ReportNarrativeService(new PermissiveValidator()).Generate(context).Blocks;
        return new ScenarioResult(findings, recommendations, actions, blocks);
    }

    private static List<ClauseTrace> Trace(ScenarioId scenario)
    {
        var planner = new NarrativeParagraphPlanner();
        var findings = ScenarioFindings(scenario);
        return findings.Select(finding =>
        {
            var families = new List<string> { "PRIMARY_FACT" };
            if (finding.FindingType is "CURRENT_SLA_RISK" or "HISTORICAL_SLA_DEGRADATION")
                families.Add("COMPARISON");
            if (finding.FindingState is "MATERIAL_BACKLOG" or "SEVERE_BACKLOG" or "MATERIAL_TAIL" or "SEVERE_TAIL" or "MATERIAL_CONCENTRATION" or "SEVERE_CONCENTRATION")
                families.Add("INTERPRETATION");
            if (finding.DataNature == "PREDICTED")
                families.Add("PREDICTIVE_CAVEAT");
            var plan = planner.Plan(
                finding.FindingType,
                "Acceptance",
                families.Select((family, index) => new NarrativeClausePlan(
                    $"{finding.Id}.{index}",
                    family == "PREDICTIVE_CAVEAT" ? "PREDICTION_CAVEAT" : "PRIMARY_FACT",
                    family == "PRIMARY_FACT"
                        ? new Dictionary<string, string> { ["subject"] = finding.FindingType, ["value"] = finding.FindingState }
                        : family == "PREDICTIVE_CAVEAT"
                            ? new Dictionary<string, string>()
                            : new Dictionary<string, string> { ["subject"] = finding.FindingType, ["value"] = finding.FindingState },
                    family)).ToList(),
                finding.EvidenceIds,
                finding.DataNature,
                finding.FindingState);
            var rendered = plan.OrderedClauses.Select(clause =>
            {
                var template = new NarrativeTemplateCatalog().Get(clause.TemplateId);
                return new NarrativeClauseComposer().Compose(template, clause.Variables, $"{plan.ParagraphId}:{clause.ClauseFamily}");
            }).ToList();
            return new ClauseTrace(
                scenario.ToString(),
                plan.SectionId,
                plan.ParagraphId,
                plan.OrderedClauses.Select(clause => clause.ClauseId).ToList(),
                plan.OrderedClauses.Select(clause => clause.ClauseFamily).ToList(),
                plan.SemanticState,
                plan.DataNature,
                plan.EvidenceReferences.ToList(),
                rendered);
        }).ToList();
    }

    private static IEnumerable<string> Sentences(string text) =>
        text.Split(['.', '!', '?'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(sentence => sentence.Length > 0);

    private static string NormalizeSentence(string sentence) =>
        string.Join(" ", sentence.Trim().ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .TrimEnd('.', '!', '?', ':', ';');

    private static ReportInsightDto ToInsight(ReportFindingDto finding) =>
        new()
        {
            Id = finding.SourceFactId,
            Family = finding.DataNature == "PREDICTED" ? "PREDICTIVE" : "ANALYTIC",
            Type = finding.FindingType switch
            {
                "CATEGORY_CONCENTRATION" => "ANALYTIC_CONTRIBUTION",
                "RESOLUTION_TAIL" => "ANALYTIC_RESOLUTION",
                "HISTORICAL_SLA_DEGRADATION" => "ANALYTIC_SLA",
                "REAL_SATISFACTION_ISSUE" => "ANALYTIC_SATISFACTION",
                "CURRENT_SLA_RISK" => "PREDICTIVE_SLA_RISK",
                "PREDICTED_SATISFACTION_SIGNAL" => "PREDICTIVE_SATISFACTION",
                _ => $"ANALYTIC_CUSTOM_{finding.FindingType}"
            },
            Title = finding.Title,
            Statement = finding.Statement,
            Description = finding.Statement,
            Status = "AVAILABLE",
            DataNature = finding.DataNature,
            SemanticCategory = finding.SemanticCategory,
            FindingType = finding.FindingType,
            FindingState = finding.FindingState,
            PopulationCount = finding.PopulationCount,
            Numerator = finding.Numerator,
            SecondaryCount = finding.SecondaryCount,
            Rate = finding.Rate,
            EvidenceIds = finding.EvidenceIds.ToList()
        };

    private static List<ReportFindingDto> ScenarioFindings(ScenarioId scenario) =>
        scenario switch
        {
            ScenarioId.S0_NO_FINDINGS => [],
            ScenarioId.S1_ACTIVITY_ONLY => [Finding("activity", "ACTIVITY_BACKLOG_GAP", "MATERIAL_BACKLOG")],
            ScenarioId.S2_ACTIVITY_PLUS_CATEGORY => [Finding("activity", "ACTIVITY_BACKLOG_GAP", "MATERIAL_BACKLOG"), Finding("category", "CATEGORY_CONCENTRATION", "MATERIAL_CONCENTRATION")],
            ScenarioId.S3_ACTIVITY_PLUS_HISTORICAL_SLA => [Finding("activity", "ACTIVITY_BACKLOG_GAP", "MATERIAL_BACKLOG"), Finding("historical", "HISTORICAL_SLA_DEGRADATION", "DEGRADED_COMPLIANCE")],
            ScenarioId.S4_HISTORICAL_SLA_PLUS_REAL_SATISFACTION => [Finding("historical", "HISTORICAL_SLA_DEGRADATION", "DEGRADED_COMPLIANCE"), Finding("real", "REAL_SATISFACTION_ISSUE", "MATERIAL_UNFAVORABLE")],
            ScenarioId.S5_PREDICTED_SATISFACTION => [Finding("predicted", "PREDICTED_SATISFACTION_SIGNAL", "MATERIAL_UNFAVORABLE", "PREDICTED")],
            ScenarioId.S6_CURRENT_SLA_MATERIAL_EXPOSURE => [Finding("current", "CURRENT_SLA_RISK", "MATERIAL_EXPOSURE", "PREDICTED")],
            ScenarioId.S7_CURRENT_SLA_CRITICAL_DOMINANT => [Finding("current", "CURRENT_SLA_RISK", "CRITICAL_DOMINANT", "PREDICTED")],
            ScenarioId.S8_CURRENT_SLA_INSUFFICIENT_COVERAGE => [Finding("current", "CURRENT_SLA_RISK", "INSUFFICIENT_DATA", "PREDICTED")],
            ScenarioId.S9_HISTORICAL_SLA_DEGRADED => [Finding("historical", "HISTORICAL_SLA_DEGRADATION", "DEGRADED_COMPLIANCE")],
            ScenarioId.S10_HISTORICAL_SLA_SEVERELY_DEGRADED => [Finding("historical", "HISTORICAL_SLA_DEGRADATION", "SEVERELY_DEGRADED_COMPLIANCE")],
            ScenarioId.S11_RESOLUTION_MATERIAL_TAIL => [Finding("resolution", "RESOLUTION_TAIL", "MATERIAL_TAIL")],
            ScenarioId.S12_RESOLUTION_SEVERE_TAIL => [Finding("resolution", "RESOLUTION_TAIL", "SEVERE_TAIL")],
            ScenarioId.S13_MULTIPLE_FINDINGS => [Finding("activity", "ACTIVITY_BACKLOG_GAP", "MATERIAL_BACKLOG"), Finding("resolution", "RESOLUTION_TAIL", "MATERIAL_TAIL"), Finding("current", "CURRENT_SLA_RISK", "MATERIAL_EXPOSURE", "PREDICTED")],
            ScenarioId.S14_ALL_DECISION_DOMAINS => [Finding("activity", "ACTIVITY_BACKLOG_GAP", "SEVERE_BACKLOG"), Finding("category", "CATEGORY_CONCENTRATION", "SEVERE_CONCENTRATION"), Finding("historical", "HISTORICAL_SLA_DEGRADATION", "SEVERELY_DEGRADED_COMPLIANCE"), Finding("current", "CURRENT_SLA_RISK", "CRITICAL_DOMINANT", "PREDICTED"), Finding("resolution", "RESOLUTION_TAIL", "SEVERE_TAIL")],
            ScenarioId.S15_OBSERVED_AVAILABLE_PREDICTIVE_UNAVAILABLE => [Finding("historical", "HISTORICAL_SLA_DEGRADATION", "DEGRADED_COMPLIANCE")],
            ScenarioId.S16_HISTORICAL_INSUFFICIENT_CURRENT_PREDICTIVE_AVAILABLE => [Finding("current", "CURRENT_SLA_RISK", "MATERIAL_EXPOSURE", "PREDICTED")],
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };

    private static ReportFindingDto Finding(string id, string type, string state, string nature = "DERIVED") =>
        new()
        {
            Id = $"finding.{id}",
            SourceFactId = $"fact.{id}",
            Statement = $"Constat {id} vérifié ({StateLabel(state)}).",
            Status = "PUBLISHED",
            State = state,
            FindingState = state,
            FindingType = type,
            DataNature = nature,
            SemanticCategory = nature == "PREDICTED" ? "PREDICTIVE_SIGNAL" : "MATERIAL_ANALYTICAL_FINDING",
            EvidenceIds = [$"evidence.{id}"],
            PopulationCount = 100,
            Numerator = 30,
            SecondaryCount = state == "CRITICAL_DOMINANT" ? 25 : 5,
            Rate = state switch
            {
                "CRITICAL_DOMINANT" => 30,
                "MATERIAL_EXPOSURE" => 25,
                "SEVERE_BACKLOG" => 25,
                "SEVERE_UNFAVORABLE" or "SEVERE_TAIL" or "SEVERELY_DEGRADED_COMPLIANCE" or "SEVERE_CONCENTRATION" => 50,
                _ => 25
            },
            MetricToMonitor = "metric"
        };

    private static ReportFindingDto CurrentSlaFinding(
        double rate,
        int criticalShare,
        string state,
        string id = "finding.current-sla") =>
        new()
        {
            Id = id,
            Statement = "Current SLA risk",
            Status = "PUBLISHED",
            FindingType = "CURRENT_SLA_RISK",
            DataNature = "PREDICTED",
            SemanticCategory = "PREDICTIVE_SIGNAL",
            EvidenceIds = ["evidence.current-sla"],
            Rate = rate,
            Numerator = 100,
            SecondaryCount = criticalShare,
            FindingState = state
        };

    private static ReportRecommendationService AuthorizedRecommendationService() =>
        new(NarrativePolicyTestRegistry.AllDecisionsResolved());

    private static ReportMetadataDto Metadata(DateTime from, DateTime to) =>
        new()
        {
            From = DateTime.SpecifyKind(from, DateTimeKind.Utc),
            To = DateTime.SpecifyKind(to, DateTimeKind.Utc),
            TimeZone = "UTC"
        };

    private static string StateLabel(string state) =>
        state switch
        {
            "MATERIAL_BACKLOG" => "backlog matériel",
            "SEVERE_BACKLOG" => "backlog sévère",
            "MATERIAL_CONCENTRATION" => "concentration matérielle",
            "SEVERE_CONCENTRATION" => "concentration sévère",
            "MATERIAL_EXPOSURE" => "exposition matérielle",
            "CRITICAL_DOMINANT" => "dominance critique",
            "MATERIAL_TAIL" => "queue matérielle",
            "SEVERE_TAIL" => "queue sévère",
            "DEGRADED_COMPLIANCE" => "conformité dégradée",
            "SEVERELY_DEGRADED_COMPLIANCE" => "conformité sévèrement dégradée",
            "MATERIAL_UNFAVORABLE" => "signal défavorable matériel",
            "INSUFFICIENT_DATA" => "couverture insuffisante",
            _ => "signal publié"
        };

    private static ReportNarrativeContextDto Context(
        List<ReportFindingDto> findings,
        IReadOnlyList<ReportRecommendationDto> recommendations,
        IReadOnlyList<ReportActionPlanItemDto> actions) =>
        new()
        {
            Metadata = new() { GeneratedAt = new DateTime(2026, 1, 1), From = new DateTime(2025, 12, 1), To = new DateTime(2025, 12, 31), TimeZone = "UTC" },
            PredictiveAsOf = new DateTime(2025, 12, 31),
            Sections =
            [
                new() { SectionId = "executive-summary", Status = "AVAILABLE" },
                new() { SectionId = "activity", Status = "AVAILABLE" },
                new() { SectionId = "performance", Status = "AVAILABLE" },
                new() { SectionId = "historical-sla", Status = "AVAILABLE" },
                new() { SectionId = "sla-intelligence", Status = "AVAILABLE" },
                new() { SectionId = "satisfaction-real", Status = "AVAILABLE" },
                new() { SectionId = "satisfaction-predicted", Status = "AVAILABLE" },
                new() { SectionId = "workload", Status = "AVAILABLE" },
                new() { SectionId = "topsis", Status = "AVAILABLE" },
                new() { SectionId = "recommendations", Status = "AVAILABLE" },
                new() { SectionId = "action-plan", Status = "AVAILABLE" },
                new() { SectionId = "methodology", Status = "AVAILABLE" }
            ],
            Kpis =
            [
                new() { KpiId = "TotalTickets", Value = 100, EvidenceIds = ["fact.total"] },
                new() { KpiId = "ClosureRate", Value = 80, EvidenceIds = ["fact.closure"] },
                new() { KpiId = "PredictiveSlaRiskRate", Value = 25, EvidenceIds = ["fact.predictive"] },
                new() { KpiId = "predictive-sla-eligible", Value = 100, EvidenceIds = ["fact.predictive"] },
                new() { KpiId = "ValidResolutionCount", Value = 100, EvidenceIds = ["fact.resolution"] },
                new() { KpiId = "HistoricalSlaEligible", Value = 100, EvidenceIds = ["fact.historical"] },
                new() { KpiId = "HistoricalSlaCompliant", Value = 75, EvidenceIds = ["fact.historical"] },
                new() { KpiId = "HistoricalSlaBreached", Value = 25, EvidenceIds = ["fact.historical"] }
            ],
            Findings = findings,
            Recommendations = recommendations.ToList(),
            ActionPlan = actions.ToList(),
            Tables = [new() { TableId = "agent-workload", RowCount = 1, EvidenceIds = ["evidence.workload"], KeyAggregates = ["Agent A: total=4"] }, new() { TableId = "topsis-ranking", RowCount = 1, EvidenceIds = ["evidence.topsis"] }],
            Topsis = new() { TotalPopulation = 100, EligibleForRanking = 10 }
        };

    private sealed record ScenarioResult(
        List<ReportFindingDto> Findings,
        IReadOnlyList<ReportRecommendationDto> Recommendations,
        IReadOnlyList<ReportActionPlanItemDto> ActionPlans,
        IReadOnlyList<ReportNarrativeBlockDto> Blocks);

    private sealed record ClauseTrace(
        string Scenario,
        string SectionId,
        string ParagraphId,
        IReadOnlyList<string> OrderedClauseIds,
        IReadOnlyList<string> ClauseFamilies,
        string SemanticState,
        string DataNature,
        IReadOnlyList<string> EvidenceIds,
        IReadOnlyList<string> RenderedClauses);

    public enum ScenarioId
    {
        S0_NO_FINDINGS,
        S1_ACTIVITY_ONLY,
        S2_ACTIVITY_PLUS_CATEGORY,
        S3_ACTIVITY_PLUS_HISTORICAL_SLA,
        S4_HISTORICAL_SLA_PLUS_REAL_SATISFACTION,
        S5_PREDICTED_SATISFACTION,
        S6_CURRENT_SLA_MATERIAL_EXPOSURE,
        S7_CURRENT_SLA_CRITICAL_DOMINANT,
        S8_CURRENT_SLA_INSUFFICIENT_COVERAGE,
        S9_HISTORICAL_SLA_DEGRADED,
        S10_HISTORICAL_SLA_SEVERELY_DEGRADED,
        S11_RESOLUTION_MATERIAL_TAIL,
        S12_RESOLUTION_SEVERE_TAIL,
        S13_MULTIPLE_FINDINGS,
        S14_ALL_DECISION_DOMAINS,
        S15_OBSERVED_AVAILABLE_PREDICTIVE_UNAVAILABLE,
        S16_HISTORICAL_INSUFFICIENT_CURRENT_PREDICTIVE_AVAILABLE
    }

    private sealed class PermissiveValidator : SmartTickets.Core.Interfaces.IReportNarrativeContextValidator
    {
        public IReadOnlyList<string> Validate(ReportNarrativeContextDto context) => [];
    }
}

internal static class EnumerableExtensions
{
    public static IEnumerable<T> Yield<T>(this T value)
    {
        yield return value;
    }
}
