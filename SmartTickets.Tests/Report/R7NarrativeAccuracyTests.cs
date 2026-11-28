using SmartTickets.Core.DTOs.Report;
using SmartTickets.Infrastructure.Services;

namespace SmartTickets.Tests.Report;

public sealed class R7NarrativeAccuracyTests
{
    [Theory]
    [InlineData(400d, 300d, "supérieure")]
    [InlineData(300d, 400d, "inférieure")]
    [InlineData(350d, 350d, "égale")]
    public void ResolutionFinding_uses_actual_average_median_relation(
        double average,
        double median,
        string expectedRelation)
    {
        var finding = AdaptResolution(new ReportInsightDto
        {
            Id = "resolution",
            Family = "ANALYTIC",
            Type = "ANALYTIC_RESOLUTION",
            FindingType = "RESOLUTION_TAIL",
            SemanticCategory = "MATERIAL_ANALYTICAL_FINDING",
            Status = "AVAILABLE",
            FindingState = "MATERIAL_TAIL",
            PopulationCount = 2044,
            EvidenceIds = ["evidence.resolution"],
            AverageMinutes = average,
            MedianMinutes = median,
            P90Minutes = 5475d
        });

        Assert.Contains(expectedRelation, finding.Comparison, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("AverageMinutes=", finding.Comparison, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(-1d, 100d)]
    [InlineData(double.NaN, 100d)]
    public void ResolutionFinding_handles_missing_or_invalid_average_and_median(
        double? average,
        double? median)
    {
        var finding = AdaptResolution(new ReportInsightDto
        {
            Id = "resolution",
            Family = "ANALYTIC",
            Type = "ANALYTIC_RESOLUTION",
            FindingType = "RESOLUTION_TAIL",
            SemanticCategory = "MATERIAL_ANALYTICAL_FINDING",
            Status = "AVAILABLE",
            FindingState = "MATERIAL_TAIL",
            PopulationCount = 2044,
            EvidenceIds = ["evidence.resolution"],
            AverageMinutes = average,
            MedianMinutes = median,
            P90Minutes = 5475d
        });

        Assert.Contains("n'est pas disponible", finding.Comparison, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void P90_median_ratio_is_descriptive_and_zero_denominator_is_unsupported()
    {
        var measured = AdaptResolution(new ReportInsightDto
        {
            Id = "resolution",
            Family = "ANALYTIC",
            Type = "ANALYTIC_RESOLUTION",
            FindingType = "RESOLUTION_TAIL",
            SemanticCategory = "MATERIAL_ANALYTICAL_FINDING",
            Status = "AVAILABLE",
            FindingState = "MATERIAL_TAIL",
            PopulationCount = 2044,
            EvidenceIds = ["evidence.resolution"],
            AverageMinutes = 3276.96d,
            MedianMinutes = 3412.50d,
            P90Minutes = 5475.13d
        });
        var zeroMedian = AdaptResolution(new ReportInsightDto
        {
            Id = "resolution-zero",
            Family = "ANALYTIC",
            Type = "ANALYTIC_RESOLUTION",
            FindingType = "RESOLUTION_TAIL",
            SemanticCategory = "MATERIAL_ANALYTICAL_FINDING",
            Status = "AVAILABLE",
            FindingState = "MATERIAL_TAIL",
            PopulationCount = 2044,
            EvidenceIds = ["evidence.resolution"],
            AverageMinutes = 100d,
            MedianMinutes = 0d,
            P90Minutes = 500d
        });

        Assert.Contains("1,60", measured.Interpretation, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("sans définir un seuil de gravité", measured.Interpretation, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("n'est pas calculable", zeroMedian.Interpretation, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Historical_sla_and_category_remain_neutral()
    {
        var historical = AdaptResolution(new ReportInsightDto
        {
            Id = "historical",
            Family = "ANALYTIC",
            Type = "ANALYTIC_SLA",
            FindingType = "HISTORICAL_SLA_DEGRADATION",
            SemanticCategory = "MATERIAL_ANALYTICAL_FINDING",
            Status = "AVAILABLE",
            FindingState = "DEGRADED_COMPLIANCE",
            PopulationCount = 2044,
            CompliantCount = 917,
            Numerator = 1127,
            Rate = 44.86d,
            EvidenceIds = ["evidence.sla"]
        });
        var category = AdaptResolution(new ReportInsightDto
        {
            Id = "category",
            Family = "ANALYTIC",
            Type = "ANALYTIC_CONTRIBUTION",
            FindingType = "CATEGORY_CONCENTRATION",
            SemanticCategory = "MATERIAL_ANALYTICAL_FINDING",
            Status = "AVAILABLE",
            FindingState = "MATERIAL_CONCENTRATION",
            PopulationCount = 2044,
            Numerator = 716,
            Rate = 35.03d,
            Category = "HelpDeskSupport",
            EvidenceIds = ["evidence.category"]
        });

        Assert.DoesNotContain("fortement dégrad", historical.Interpretation, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("aucune cause", historical.Interpretation, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("contribution observée la plus élevée", category.Statement, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("surcharge", category.Statement, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Predictive_clause_separates_open_population_from_historical_period()
    {
        var clause = new NarrativeClauseComposer().Compose(
            new NarrativeTemplateCatalog().Get("PREDICTIVE_SIGNAL"),
            new Dictionary<string, string>
            {
                ["population"] = "102",
                ["asOf"] = "25 novembre 2026"
            },
            "predictive.sla");

        Assert.Contains("tickets ouverts éligibles", clause, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("histor", clause, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("historique de dépassement observé", clause, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Real_satisfaction_finding_uses_recorded_note_denominator_and_historical_context()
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
        var finding = Assert.Single(new ReportFindingGateService().AdaptInsights(
            [insight],
            new ReportMetadataDto
            {
                From = new DateTime(2026, 8, 1, 0, 0, 0, DateTimeKind.Utc),
                To = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc)
            }));

        Assert.Contains("30", finding.Statement, StringComparison.Ordinal);
        Assert.Contains("2044", finding.Statement, StringComparison.Ordinal);
        Assert.Contains("notes réellement enregistrées", finding.Statement, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(
            "2 044 notes enregistrées sur 2 044 tickets clôturés éligibles",
            finding.PopulationLabel.Replace('\u202f', ' '));
        Assert.Equal(new DateTime(2026, 8, 1, 0, 0, 0, DateTimeKind.Utc), finding.HistoricalPeriodFrom);
        Assert.Null(finding.PredictiveAsOf);
    }

    [Fact]
    public void Review_plan_can_be_generated_without_operational_recommendation()
    {
        var finding = AdaptResolution(new ReportInsightDto
        {
            Id = "resolution",
            Family = "ANALYTIC",
            Type = "ANALYTIC_RESOLUTION",
            FindingType = "RESOLUTION_TAIL",
            SemanticCategory = "MATERIAL_ANALYTICAL_FINDING",
            Status = "AVAILABLE",
            FindingState = "MATERIAL_TAIL",
            PopulationCount = 2044,
            EvidenceIds = ["evidence.resolution"],
            AverageMinutes = 3276.96d,
            MedianMinutes = 3412.50d,
            P90Minutes = 5475.13d
        });
        var steps = new ReportActionPlanService().BuildFromFindings([finding], []);

        var step = Assert.Single(steps);
        Assert.Equal(finding.Id, step.FindingId);
        Assert.Empty(step.RecommendationId);
        Assert.Contains("Examiner", step.RecommendedAction, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("HUMAN_REVIEW", step.ActionPlanState);
    }

    private static ReportFindingDto AdaptResolution(ReportInsightDto insight)
    {
        var completeInsight = new ReportInsightDto
        {
            Id = insight.Id,
            Family = insight.Family,
            Type = insight.Type,
            Title = insight.FindingType == "RESOLUTION_TAIL"
                ? "Durées de résolution observées"
                : insight.FindingType == "HISTORICAL_SLA_DEGRADATION"
                    ? "Conformité SLA historique observée"
                    : "Contribution par catégorie",
            Statement = insight.FindingType == "RESOLUTION_TAIL"
                ? "Les durées observées permettent une comparaison moyenne-médiane."
                : insight.FindingType == "HISTORICAL_SLA_DEGRADATION"
                    ? "Les taux de conformité et de dépassement décrivent la cohorte SLA historique."
                    : "La catégorie présente la contribution observée la plus élevée.",
            FindingType = insight.FindingType,
            SemanticCategory = insight.SemanticCategory,
            Status = insight.Status,
            FindingState = insight.FindingState,
            Population = insight.Population,
            PopulationCount = insight.PopulationCount,
            NoteCount = insight.NoteCount,
            Numerator = insight.Numerator,
            CompliantCount = insight.CompliantCount,
            SecondaryCount = insight.SecondaryCount,
            Rate = insight.Rate,
            Category = insight.Category,
            AverageMinutes = insight.AverageMinutes,
            MedianMinutes = insight.MedianMinutes,
            P25Minutes = insight.P25Minutes,
            P75Minutes = insight.P75Minutes,
            P90Minutes = insight.P90Minutes,
            PredictiveAsOf = insight.PredictiveAsOf,
            EvidenceIds = insight.EvidenceIds.ToList(),
            SourceId = insight.SourceId,
            DataNature = insight.DataNature
        };
        return Assert.Single(new ReportFindingGateService().AdaptInsights([completeInsight]));
    }
}
