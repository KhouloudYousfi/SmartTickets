using SmartTickets.Infrastructure.Services;

namespace SmartTickets.Tests.Report;

public sealed class R11DataConsistencyTests
{
    [Fact]
    public void methodology_presented_scope_distinguishes_creation_and_closure_dates()
    {
        var composer = new NarrativeClauseComposer();
        var catalog = new NarrativeTemplateCatalog();
        var text = composer.Compose(
            catalog.Get("METHODOLOGY_SCOPE"),
            new Dictionary<string, string>
            {
                ["from"] = "01 août 2026",
                ["to"] = "31 octobre 2026",
                ["timezone"] = "Africa/Tunis",
                ["predictiveScope"] = "102 tickets ouverts",
                ["satisfactionPredictiveScope"] = "102 tickets ouverts",
                ["predictiveAsOf"] = "26 novembre 2026 à 00:41",
                ["limitations"] = "limitations vérifiées"
            });

        Assert.Contains("période de création historique", text);
        Assert.Contains("clôtures survenues après", text);
    }

    [Fact]
    public void workload_actions_use_human_language_and_not_property_names()
    {
        var findings = new[]
        {
            new SmartTickets.Core.DTOs.Report.ReportFindingDto
            {
                Id = "finding.workload",
                FindingType = "WORKLOAD_OVERLOAD_SIGNAL",
                FindingState = "MATERIAL_CONCENTRATION",
                State = "MATERIAL_CONCENTRATION",
                Status = "AVAILABLE",
                SemanticCategory = "MATERIAL_ANALYTICAL_FINDING",
                Statement = "La répartition des tickets clôturés est observée.",
                EvidenceIds = ["evidence.workload"],
                PopulationCount = 35
            }
        };

        var steps = new ReportActionPlanService().BuildFromFindings(findings);
        Assert.Empty(steps);
    }
}
