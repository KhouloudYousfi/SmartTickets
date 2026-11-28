using SmartTickets.Core.DTOs.Report;
using SmartTickets.Infrastructure.Services;

namespace SmartTickets.Tests.Report;

public sealed class R9EditorialAuditTests
{
    [Fact]
    public void Category_and_recorded_satisfaction_findings_do_not_generate_reviews()
    {
        var findings = new[]
        {
            new ReportFindingDto
            {
                Id = "finding.category",
                FindingType = "CATEGORY_CONCENTRATION",
                FindingState = "MATERIAL_CONCENTRATION",
                State = "MATERIAL_CONCENTRATION",
                Status = "AVAILABLE",
                SemanticCategory = "MATERIAL_ANALYTICAL_FINDING",
                Statement = "HelpDeskSupport est la catégorie la plus représentée.",
                EvidenceIds = ["evidence.category"]
            },
            new ReportFindingDto
            {
                Id = "finding.satisfaction",
                FindingType = "REAL_SATISFACTION_ISSUE",
                FindingState = "NO_UNFAVORABLE_SIGNAL",
                State = "NO_UNFAVORABLE_SIGNAL",
                Status = "AVAILABLE",
                SemanticCategory = "MATERIAL_ANALYTICAL_FINDING",
                Statement = "30 notes sont défavorables sur 2044 évaluations enregistrées.",
                EvidenceIds = ["evidence.satisfaction"],
                NoteCount = 2044,
                Numerator = 30,
                Rate = 1.47d
            }
        };

        var recommendations = new ReportRecommendationService(
            NarrativePolicyTestRegistry.AllDecisionsResolved())
            .GenerateFromFindings(findings);

        Assert.Empty(recommendations);
    }

    [Fact]
    public void Review_plan_contains_only_supported_analytical_review_types()
    {
        var findings = new[]
        {
            Finding("finding.category", "CATEGORY_CONCENTRATION"),
            Finding("finding.satisfaction", "REAL_SATISFACTION_ISSUE"),
            Finding("finding.resolution", "RESOLUTION_TAIL"),
            Finding("finding.sla", "HISTORICAL_SLA_DEGRADATION"),
            Finding("finding.risk", "CURRENT_SLA_RISK")
        };

        var steps = new ReportActionPlanService().BuildFromFindings(findings);

        Assert.Equal(3, steps.Count);
        Assert.DoesNotContain(steps, step => step.FindingId == "finding.category");
        Assert.DoesNotContain(steps, step => step.FindingId == "finding.satisfaction");
        Assert.All(steps, step =>
        {
            Assert.False(string.IsNullOrWhiteSpace(step.RecommendedAction));
            Assert.False(string.IsNullOrWhiteSpace(step.Objective));
            Assert.DoesNotContain("Revue proposée", step.RecommendedAction);
            Assert.DoesNotContain("Pour approfondir", step.RecommendedAction);
        });
    }

    [Fact]
    public void Business_narrative_clauses_use_direct_language()
    {
        var composer = new NarrativeClauseComposer();
        var catalog = new NarrativeTemplateCatalog();

        var interpretation = composer.Compose(
            catalog.Get("INTERPRETATION"),
            new Dictionary<string, string>
            {
                ["text"] = "La moyenne est inférieure à la médiane."
            });
        var recommendation = composer.Compose(
            catalog.Get("RECOMMENDATION"),
            new Dictionary<string, string>
            {
                ["text"] = "Vérifier les dossiers dont la durée dépasse la médiane."
            });

        Assert.Equal("La moyenne est inférieure à la médiane.", interpretation);
        Assert.Equal("Vérifier les dossiers dont la durée dépasse la médiane.", recommendation);
    }

    [Fact]
    public void Satisfaction_finding_keeps_recorded_evaluation_denominator()
    {
        var insight = new ReportInsightDto
        {
            Id = "real-satisfaction",
            Family = "ANALYTIC",
            Type = "ANALYTIC_SATISFACTION",
            FindingType = "REAL_SATISFACTION_ISSUE",
            SemanticCategory = "MATERIAL_ANALYTICAL_FINDING",
            Status = "AVAILABLE",
            FindingState = "NO_UNFAVORABLE_SIGNAL",
            PopulationCount = 2044,
            NoteCount = 2044,
            Numerator = 30,
            Rate = 1.47d,
            EvidenceIds = ["evidence.satisfaction"]
        };

        var finding = Assert.Single(new ReportFindingGateService().AdaptInsights([insight]));

        Assert.Contains("2044", finding.Statement);
        Assert.Contains("30", finding.Statement);
        Assert.Contains("notes réellement enregistrées", finding.Statement);
    }

    [Fact]
    public void Predictive_and_historical_period_context_remain_separate()
    {
        var finding = new ReportFindingDto
        {
            Id = "finding.risk",
            FindingType = "CURRENT_SLA_RISK",
            Status = "AVAILABLE",
            SemanticCategory = "PREDICTIVE_SIGNAL",
            PredictiveAsOf = new DateTime(2026, 11, 25, 23, 25, 0, DateTimeKind.Utc),
            PopulationLabel = "102 tickets ouverts éligibles",
            HistoricalPeriodFrom = null,
            HistoricalPeriodTo = null
        };

        Assert.NotNull(finding.PredictiveAsOf);
        Assert.Null(finding.HistoricalPeriodFrom);
        Assert.Null(finding.HistoricalPeriodTo);
        Assert.Contains("ouverts", finding.PopulationLabel);
    }

    [Fact]
    public void R10_review_actions_use_tickets_and_keep_supported_types_only()
    {
        var findings = new[]
        {
            Finding("finding.resolution", "RESOLUTION_TAIL"),
            Finding("finding.sla", "HISTORICAL_SLA_DEGRADATION"),
            Finding("finding.risk", "CURRENT_SLA_RISK"),
            Finding("finding.category", "CATEGORY_CONCENTRATION"),
            Finding("finding.satisfaction", "REAL_SATISFACTION_ISSUE")
        };

        var steps = new ReportActionPlanService().BuildFromFindings(findings);

        Assert.Equal(3, steps.Count);
        Assert.All(steps, step =>
        {
            Assert.Contains("tickets", step.RecommendedAction, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("dossiers", step.RecommendedAction, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Revue humaine suggérée", step.RecommendedAction);
            Assert.DoesNotContain("action métier approuvée", step.RecommendedAction);
            Assert.DoesNotContain("Pour approfondir", step.RecommendedAction);
            Assert.DoesNotContain("Revue proposée", step.RecommendedAction);
        });
        Assert.DoesNotContain(steps, step => step.FindingId == "finding.category");
        Assert.DoesNotContain(steps, step => step.FindingId == "finding.satisfaction");
    }

    private static ReportFindingDto Finding(string id, string type) =>
        new()
        {
            Id = id,
            FindingType = type,
            FindingState = type switch
            {
                "RESOLUTION_TAIL" => "MATERIAL_TAIL",
                "HISTORICAL_SLA_DEGRADATION" => "DEGRADED_COMPLIANCE",
                "CURRENT_SLA_RISK" => "MATERIAL_EXPOSURE",
                _ => "AVAILABLE"
            },
            State = type switch
            {
                "RESOLUTION_TAIL" => "MATERIAL_TAIL",
                "HISTORICAL_SLA_DEGRADATION" => "DEGRADED_COMPLIANCE",
                "CURRENT_SLA_RISK" => "MATERIAL_EXPOSURE",
                _ => "AVAILABLE"
            },
            Status = "AVAILABLE",
            DataNature = type == "CURRENT_SLA_RISK" ? "PREDICTED" : "DERIVED",
            SemanticCategory = type == "CURRENT_SLA_RISK" ? "PREDICTIVE_SIGNAL" : "MATERIAL_ANALYTICAL_FINDING",
            Statement = "Constat analytique.",
            EvidenceIds = [$"evidence.{id}"],
            PopulationCount = type == "CURRENT_SLA_RISK" ? 102 : 2044
        };
}
