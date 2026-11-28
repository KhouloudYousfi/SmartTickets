using SmartTickets.Core.DTOs.Report;
using SmartTickets.Core.Interfaces;
using SmartTickets.Infrastructure.Services;

namespace SmartTickets.Tests.Report;

public sealed class ReportNarrativeServiceTests
{
    [Fact]
    public void Paragraph_planner_preserves_structure_without_rendering_prose()
    {
        var planner = new NarrativeParagraphPlanner();
        var plan = planner.Plan(
            "current-sla-intelligence",
            "Detail",
            "CURRENT_SLA_DETAIL",
            new Dictionary<string, string>
            {
                ["eligible"] = "600",
                ["succeeded"] = "600",
                ["risk"] = "127",
                ["rate"] = "21.2",
                ["critical"] = "123",
                ["criticalRisk"] = "123",
                ["high"] = "4"
            },
            ["evidence.sla"],
            "PREDICTED",
            "CRITICAL_DOMINANT");

        Assert.Equal("current-sla-intelligence", plan.SectionId);
        Assert.Equal("Detail", plan.ParagraphRole);
        Assert.Equal("PREDICTED", plan.DataNature);
        Assert.Equal("CRITICAL_DOMINANT", plan.SemanticState);
        Assert.Equal("CURRENT_SLA_DETAIL", Assert.Single(plan.OrderedClauses).TemplateId);
        Assert.Equal("127", plan.PrimaryFact);
        Assert.Equal(["evidence.sla"], plan.EvidenceReferences);
    }

    [Fact]
    public void Clause_variation_is_deterministic_and_keeps_prediction_caveat_semantics()
    {
        var composer = new NarrativeClauseComposer();
        var template = new NarrativeTemplate("PREDICTION_CAVEAT", "PredictionCaveat", "1.0", [], ["PredictiveClaim"], ["AVAILABLE"]);
        var first = composer.Compose(template, new Dictionary<string, string>(), "finding.1");
        var second = composer.Compose(template, new Dictionary<string, string>(), "finding.1");

        Assert.Equal(first, second);
        Assert.Contains("prédict", first, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("histor", first, StringComparison.OrdinalIgnoreCase);

        var variants = Enumerable.Range(1, 20)
            .Select(index => composer.Compose(template, new Dictionary<string, string>(), $"finding.{index}"))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        Assert.True(variants.Count >= 2);
    }

    [Theory]
    [InlineData("PRIMARY_FACT")]
    [InlineData("COMPARISON")]
    [InlineData("INTERPRETATION")]
    [InlineData("QUALIFICATION")]
    [InlineData("LIMITATION")]
    [InlineData("EVIDENCE_SUMMARY")]
    [InlineData("RECOMMENDATION")]
    [InlineData("ACTION_RATIONALE")]
    public void Major_clause_families_have_deterministic_controlled_variants(string templateId)
    {
        var composer = new NarrativeClauseComposer();
        var catalog = new NarrativeTemplateCatalog();
        var template = catalog.Get(templateId);
        var variables = template.RequiredVariables.ToDictionary(
            variable => variable,
            variable => variable == "subject" ? "le signal" : variable == "value" ? "42 %" : "un suivi ciblé",
            StringComparer.Ordinal);

        var variants = Enumerable.Range(1, 20)
            .Select(index => composer.Compose(template, variables, $"{templateId}.finding.{index}"))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var repeat = composer.Compose(template, variables, $"{templateId}.finding.1");

        Assert.Equal(repeat, composer.Compose(template, variables, $"{templateId}.finding.1"));
        Assert.True(variants.Count >= 2, $"{templateId} should vary across stable finding keys.");
    }

    [Fact]
    public void Critical_dominant_paragraph_plan_contains_multiple_ordered_clauses()
    {
        var planner = new NarrativeParagraphPlanner();
        var plan = planner.Plan(
            "current-sla-intelligence",
            "Analysis",
            [
                new("primary", "PRIMARY_FACT", new Dictionary<string, string> { ["subject"] = "le risque SLA", ["value"] = "21,2 %" }, "PRIMARY_FACT"),
                new("composition", "CURRENT_SLA_DETAIL", new Dictionary<string, string>
                {
                    ["eligible"] = "600", ["succeeded"] = "600", ["risk"] = "127", ["rate"] = "21,2",
                    ["critical"] = "123", ["criticalRisk"] = "123", ["high"] = "4", ["coverage"] = "100", ["failures"] = "0"
                }, "CRITICAL_COMPOSITION"),
                new("qualification", "PREDICTION_CAVEAT", new Dictionary<string, string>(), "QUALIFICATION"),
                new("recommendation", "RECOMMENDATION", new Dictionary<string, string> { ["text"] = "examiner les tickets critiques" }, "RECOMMENDATION")
            ],
            ["evidence.sla"],
            "PREDICTED",
            "CRITICAL_DOMINANT");

        Assert.Equal(4, plan.OrderedClauses.Count);
        Assert.Equal(
            ["PRIMARY_FACT", "CRITICAL_COMPOSITION", "QUALIFICATION", "RECOMMENDATION"],
            plan.OrderedClauses.Select(clause => clause.ClauseFamily));
    }

    [Fact]
    public void Finding_narrative_deduplicates_generic_clauses_and_preserves_two_decisions()
    {
        var context = CreateContext();
        context.Findings.Add(new()
        {
            Id = "finding.current-sla",
            FindingType = "CURRENT_SLA_RISK",
            FindingState = "CRITICAL_DOMINANT",
            State = "CRITICAL_DOMINANT",
            DataNature = "PREDICTED",
            Statement = "127 tickets présentent un risque SLA prédictif, dont 123 critiques.",
            Comparison = "Comparaison au seuil de publication de 20 %.",
            Interpretation = "Ce résultat décrit une exposition prédictive actuelle et ne permet pas d'inférer une cause.",
            Limitation = "La prédiction courante ne constitue pas un historique et ne permet pas d'inférer une cause.",
            Status = "PUBLISHED",
            EvidenceIds = ["evidence.current-sla"]
        });
        context.Recommendations.AddRange(
        [
            new()
            {
                Id = "recommendation.material",
                FindingId = "finding.current-sla",
                RecommendationState = "MATERIAL_EXPOSURE",
                Action = "Revoir le portefeuille High/Critical.",
                Status = "AVAILABLE"
            },
            new()
            {
                Id = "recommendation.critical",
                FindingId = "finding.current-sla",
                RecommendationState = "CRITICAL_DOMINANT",
                Action = "Revoir en priorité les tickets Critical.",
                Status = "AVAILABLE"
            }
        ]);

        var block = Assert.Single(
            new ReportNarrativeService(new NoopValidator()).Generate(context).Blocks,
            item => item.TemplateId == "FINDING_DETAIL");

        Assert.Contains("127 tickets", block.RenderedText);
        Assert.Contains("123 critiques", block.RenderedText);
        Assert.DoesNotContain("Comparaison au seuil", block.RenderedText);
        Assert.DoesNotContain("Revoir le portefeuille", block.RenderedText);
        Assert.DoesNotContain("traiter en priorité", block.RenderedText);
        Assert.DoesNotContain("urgence", block.RenderedText, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, block.RenderedText.Split("cause", StringSplitOptions.RemoveEmptyEntries).Length - 1);
    }

    [Fact]
    public void Single_recommendation_is_rendered_separately_from_finding_narrative()
    {
        var context = CreateContext();
        context.Findings.Add(new()
        {
            Id = "finding.backlog",
            FindingType = "ACTIVITY_BACKLOG_GAP",
            FindingState = "MATERIAL_BACKLOG",
            State = "MATERIAL_BACKLOG",
            DataNature = "OBSERVED",
            Statement = "L'écart observé atteint 20 tickets.",
            Interpretation = "L'écart signale un déséquilibre de flux.",
            Status = "PUBLISHED",
            EvidenceIds = ["evidence.backlog"]
        });
        context.Recommendations.Add(new()
        {
            Id = "recommendation.backlog",
            FindingId = "finding.backlog",
            RecommendationState = "MATERIAL_BACKLOG",
            Action = "Suivre le rapport entre créations et clôtures.",
            Status = "AVAILABLE"
        });

        var block = Assert.Single(
            new ReportNarrativeService(new NoopValidator()).Generate(context).Blocks,
            item => item.TemplateId == "FINDING_DETAIL");

        Assert.Contains("déséquilibre de flux", block.RenderedText);
        Assert.DoesNotContain("Suivre le rapport", block.RenderedText);
    }

    [Fact]
    public void Generate_is_deterministic_and_keeps_only_normative_sections_gated()
    {
        var context = CreateContext();
        var service = new ReportNarrativeService(new NoopValidator());

        var first = service.Generate(context).Blocks;
        var second = service.Generate(context).Blocks;

        Assert.Equal(
            first.Select(block => (block.BlockId, block.RenderedText)),
            second.Select(block => (block.BlockId, block.RenderedText)));
        Assert.DoesNotContain(first, block => block.SectionId == "findings-recommendations" &&
                                              block.Status == "NOT_AUTHORIZED");
        Assert.Contains(first, block => block.SectionId == "action-plan" &&
                                        block.Status == "NOT_AUTHORIZED");
    }

    [Fact]
    public void Generate_marks_predictive_signal_as_non_historical()
    {
        var blocks = new ReportNarrativeService(new NoopValidator()).Generate(CreateContext()).Blocks;

        var caveat = Assert.Single(
            blocks,
            block => block.SectionId == "current-sla-intelligence"
                && block.RenderedText.Contains("ne constitue pas une mesure historique", StringComparison.Ordinal));
        Assert.Equal("PredictiveClaim", caveat.ClaimType);
    }

    [Fact]
    public void Generate_emits_one_current_sla_caveat_without_legacy_duplicate()
    {
        var blocks = new ReportNarrativeService(new NoopValidator()).Generate(CreateContext()).Blocks
            .Where(block => block.SectionId == "current-sla-intelligence")
            .ToList();
        var rendered = string.Join(" ", blocks.Select(block => block.RenderedText));

        Assert.Equal(1, CountOccurrences(rendered, "historique"));
        Assert.DoesNotContain(blocks, block => block.TemplateId == "PREDICTION_CAVEAT");
        Assert.DoesNotContain(rendered, "Cette information est prédictive et ne constitue pas une mesure historique");
    }

    [Fact]
    public void Generate_does_not_reintroduce_legacy_workload_wording()
    {
        var rendered = string.Join(" ", new ReportNarrativeService(new NoopValidator()).Generate(CreateContext()).Blocks
            .Where(block => block.SectionId == "workload")
            .Select(block => block.RenderedText));

        Assert.DoesNotContain("Le niveau observé pour la répartition observée", rendered);
        Assert.DoesNotContain("les volumes les plus représentés", rendered);
        Assert.DoesNotContain("Cette concentration décrit", rendered);
    }

    [Fact]
    public void Generate_covers_all_official_sections_with_content_or_explicit_gate()
    {
        var context = CreateContext();

        var blocks = new ReportNarrativeService(new NoopValidator()).Generate(context).Blocks;
        var officialSections = new[]
        {
            "executive-summary", "activity", "resolution-time", "historical-sla",
            "current-sla-intelligence", "real-satisfaction-notes", "predicted-satisfaction",
            "workload", "topsis", "findings-recommendations", "action-plan", "methodology-limitations"
        };

        foreach (var section in officialSections)
        {
            var sectionBlocks = blocks.Where(block => block.SectionId == section).ToList();
            Assert.NotEmpty(sectionBlocks);
            Assert.Contains(sectionBlocks, block =>
                !string.IsNullOrWhiteSpace(block.RenderedText) ||
                block.Status is "NOT_AUTHORIZED" or "NOT_AVAILABLE" or "FAILED");
        }

        Assert.Contains(blocks.Where(block => block.SectionId == "workload"), block => block.RenderedText.Contains("Agent A"));
        Assert.Contains(blocks.Where(block => block.SectionId == "topsis"), block => block.RenderedText.Contains("TOPSIS"));
        var methodology = string.Join(" ", blocks.Where(block => block.SectionId == "methodology-limitations").Select(block => block.RenderedText));
        Assert.DoesNotContain("ModelEvaluation", methodology);
        Assert.DoesNotContain("AVAILABLE", methodology);
    }

    [Fact]
    public void Findings_gate_uses_published_findings_not_insights()
    {
        var context = CreateContext();
        context.Sections.RemoveAll(item => item.SectionId == "recommendations");
        context.Sections.Add(new() { SectionId = "recommendations", Status = "AVAILABLE" });
        context.Findings.AddRange(
        [
            new() { Id = "finding.1", Statement = "Observation publiée", Status = "PUBLISHED", EvidenceIds = ["evidence.1"] },
            new() { Id = "finding.2", Statement = "Observation non publiée", Status = "NOT_AUTHORIZED" }
        ]);
        context.Insights.AddRange(
        [
            new() { Id = "insight.1", Family = "ANALYTIC", Type = "ANALYTIC_CONTEXT", Status = "AVAILABLE", EvidenceIds = ["evidence.i1"] },
            new() { Id = "insight.2", Family = "PREDICTIVE", Type = "PREDICTIVE_SIGNAL", Status = "AVAILABLE", EvidenceIds = ["evidence.i2"] },
            new() { Id = "insight.3", Family = "ANALYTIC", Type = "ANALYTIC_CONTEXT", Status = "AVAILABLE", EvidenceIds = ["evidence.i3"] }
        ]);

        var blocks = new ReportNarrativeService(new NoopValidator())
            .Generate(context).Blocks;
        var findingBlock = blocks
            .Single(block => block.TemplateId == "GATED_FINDING");

        Assert.Single(blocks, block => block.TemplateId == "FINDING_DETAIL");
        Assert.Equal("Les constats disponibles sont présentés ci-dessous.", findingBlock.RenderedText);
    }

    [Fact]
    public void Generate_publishes_demonstrated_finding_statements_without_recommendations()
    {
        var context = CreateContext();
        context.Findings.Add(new()
        {
            Id = "finding.1",
            Statement = "Les tickets prioritaires présentent un délai médian supérieur.",
            Status = "PUBLISHED",
            EvidenceIds = ["evidence.1"]
        });

        var blocks = new ReportNarrativeService(new NoopValidator()).Generate(context).Blocks;

        var finding = Assert.Single(blocks, block => block.TemplateId == "FINDING_DETAIL");
        Assert.Equal("AVAILABLE", finding.Status);
        Assert.Contains("Les tickets prioritaires", finding.RenderedText);
        Assert.Empty(context.Recommendations);
    }

    [Theory]
    [InlineData("ACTIVITY_BACKLOG_GAP", "MATERIAL_BACKLOG", "OBSERVED")]
    [InlineData("RESOLUTION_TAIL", "SEVERE_TAIL", "DERIVED")]
    [InlineData("HISTORICAL_SLA_DEGRADATION", "DEGRADED_COMPLIANCE", "DERIVED")]
    [InlineData("CATEGORY_CONCENTRATION", "MATERIAL_CONCENTRATION", "DERIVED")]
    [InlineData("CURRENT_SLA_RISK", "CRITICAL_DOMINANT", "PREDICTED")]
    public void Generate_renders_published_finding_with_its_business_state(
        string findingType,
        string findingState,
        string dataNature)
    {
        var context = CreateContext();
        context.Findings.Add(new()
        {
            Id = $"finding.{findingType}",
            FindingType = findingType,
            FindingState = findingState,
            State = findingState,
            DataNature = dataNature,
            Title = findingType,
            Statement = $"Constat {findingState}.",
            Status = "PUBLISHED",
            PopulationCount = 10,
            EvidenceIds = [$"evidence.{findingType}"]
        });

        var block = Assert.Single(
            new ReportNarrativeService(new NoopValidator()).Generate(context).Blocks,
            item => item.TemplateId == "FINDING_DETAIL");

        Assert.Equal(findingState, block.SemanticState);
        Assert.Equal("AVAILABLE", block.Status);
        Assert.False(string.IsNullOrWhiteSpace(block.RenderedText));
        Assert.Contains(findingState, block.RenderedText);
    }

    [Fact]
    public void Section_purpose_is_not_used_as_public_scope()
    {
        var context = CreateContext();
        context.Sections.Clear();
        context.Sections.Add(new() { SectionId = "custom-section", Status = "AVAILABLE", SectionPurpose = "Relier les actions aux preuves du Report." });

        var block = new ReportNarrativeService(new NoopValidator()).Generate(context).Blocks
            .First(item => item.SectionId == "custom-section");

        Assert.DoesNotContain("Relier les actions", block.RenderedText);
        Assert.DoesNotContain("Relier les actions", block.Variables.Values);
    }

    [Fact]
    public void Generate_uses_section_specific_analysis_instead_of_descriptive_scope()
    {
        var blocks = new ReportNarrativeService(new NoopValidator()).Generate(CreateContext()).Blocks;

        var activity = Assert.Single(
            blocks,
            block => block.SectionId == "activity" && block.TemplateId == "SECTION_ANALYSIS");
        var resolution = Assert.Single(
            blocks,
            block => block.SectionId == "resolution-time" && block.TemplateId == "SECTION_ANALYSIS");

        Assert.Contains("tickets ont été créés", activity.RenderedText);
        Assert.Contains("médiane", resolution.RenderedText);
        Assert.DoesNotContain(blocks.Where(block => block.SectionId is "activity" or "resolution-time"),
            block => block.TemplateId == "DESCRIPTIVE_SCOPE");
    }

    [Fact]
    public void Generate_keeps_predicted_and_real_satisfaction_narratives_separate()
    {
        var blocks = new ReportNarrativeService(new NoopValidator()).Generate(CreateContext()).Blocks;

        var real = Assert.Single(
            blocks,
            block => block.SectionId == "real-satisfaction-notes" && block.TemplateId == "SECTION_ANALYSIS");
        var predicted = Assert.Single(
            blocks,
            block => block.SectionId == "predicted-satisfaction" && block.TemplateId == "SECTION_ANALYSIS");

        Assert.Contains("notes réellement enregistrées", real.RenderedText);
        Assert.Equal("DERIVED", real.DataNature);
        Assert.Contains("prédictions de satisfaction", predicted.RenderedText);
        Assert.Equal("PREDICTED", predicted.DataNature);
        Assert.DoesNotContain("dépassement SLA", predicted.RenderedText);
    }

    [Fact]
    public void Generate_describes_topsis_as_a_prioritization_signal()
    {
        var block = Assert.Single(
            new ReportNarrativeService(new NoopValidator()).Generate(CreateContext()).Blocks,
            item => item.SectionId == "topsis" && item.TemplateId == "SECTION_ANALYSIS");

        Assert.Contains("support de décision", block.RenderedText);
        Assert.Contains("preuve causale", block.RenderedText);
    }

    private static ReportNarrativeContextDto CreateContext() => new()
    {
        Metadata = new ReportMetadataDto
        {
            GeneratedAt = new DateTime(2026, 1, 1),
            From = new DateTime(2025, 12, 1),
            To = new DateTime(2026, 1, 1),
            TimeZone = "UTC"
        },
        Sections =
        [
            new() { SectionId = "sla-intelligence", Status = "AVAILABLE", SectionPurpose = "Signal SLA courant." },
            new() { SectionId = "executive-summary", Status = "AVAILABLE" },
            new() { SectionId = "performance", Status = "AVAILABLE" },
            new() { SectionId = "historical-sla", Status = "AVAILABLE" },
            new() { SectionId = "satisfaction-real", Status = "AVAILABLE" },
            new() { SectionId = "satisfaction-predicted", Status = "AVAILABLE" },
            new() { SectionId = "workload", Status = "AVAILABLE" },
            new() { SectionId = "topsis", Status = "AVAILABLE" },
            new() { SectionId = "recommendations", Status = "NOT_AUTHORIZED" },
            new() { SectionId = "action-plan", Status = "NOT_AUTHORIZED" },
            new() { SectionId = "methodology", Status = "AVAILABLE", EvidenceIds = ["evidence.methodology"] },
            new() { SectionId = "limitations", Status = "AVAILABLE" },
            new() { SectionId = "activity", Status = "AVAILABLE", SectionPurpose = "Activité observée." }
        ],
        Tables =
        [
            new() { TableId = "agent-workload", RowCount = 2, EvidenceIds = ["evidence.agent-workload"], KeyAggregates = ["Agent A: total=4"] },
            new() { TableId = "topsis-ranking", RowCount = 1, EvidenceIds = ["evidence.topsis"], KeyAggregates = ["Rank=1"] }
        ],
        Kpis =
        [
            new() { KpiId = "TotalTickets", Value = 10, EvidenceIds = ["fact.total-tickets"] },
            new() { KpiId = "ClosureRate", Value = 80, EvidenceIds = ["fact.closure-rate"] },
            new() { KpiId = "PredictiveSlaRiskRate", Value = 20, EvidenceIds = ["fact.predictive-sla-risk-rate"] }
        ]
    };

    private sealed class NoopValidator : IReportNarrativeContextValidator
    {
        public IReadOnlyList<string> Validate(ReportNarrativeContextDto context) => Array.Empty<string>();
    }

    private static int CountOccurrences(string value, string fragment)
    {
        var count = 0;
        var index = 0;
        while ((index = value.IndexOf(fragment, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += fragment.Length;
        }

        return count;
    }
}
