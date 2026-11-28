namespace SmartTickets.Infrastructure.Services;

public sealed record NarrativeTemplate(
    string TemplateId,
    string Family,
    string Version,
    IReadOnlyList<string> RequiredVariables,
    IReadOnlyList<string> AllowedClaims,
    IReadOnlyList<string> RequiredStates,
    string? FallbackTemplateId = null);

public interface INarrativeTemplateCatalog
{
    NarrativeTemplate Get(string templateId);
    bool TryGet(string templateId, out NarrativeTemplate template);
}

public sealed class NarrativeTemplateCatalog : INarrativeTemplateCatalog
{
    private readonly IReadOnlyDictionary<string, NarrativeTemplate> _templates =
        new Dictionary<string, NarrativeTemplate>(StringComparer.Ordinal)
        {
            ["CONTEXT_PERIOD"] = new("CONTEXT_PERIOD", "Context", "1.0", ["from", "to"], ["FactualClaim"], ["AVAILABLE"]),
            ["OBSERVED_VOLUME"] = new("OBSERVED_VOLUME", "Observation", "1.0", ["value"], ["FactualClaim"], ["AVAILABLE"]),
            ["CLOSURE_RATE"] = new("CLOSURE_RATE", "Metric", "1.0", ["cohortClosed", "cohortEligible", "rate"], ["DerivedClaim"], ["AVAILABLE"]),
            ["OBSERVED_SLA"] = new("OBSERVED_SLA", "Metric", "1.0", ["eligible", "compliant", "breached", "rate"], ["DerivedClaim"], ["AVAILABLE"]),
            ["PREDICTIVE_SIGNAL"] = new("PREDICTIVE_SIGNAL", "PredictionCaveat", "1.0", ["population", "asOf"], ["PredictiveClaim"], ["AVAILABLE", "PARTIAL"]),
            ["CURRENT_SLA_DETAIL"] = new("CURRENT_SLA_DETAIL", "PredictionCaveat", "1.0", ["eligible", "succeeded", "risk", "rate", "critical", "criticalRisk", "high", "coverage", "failures"], ["PredictiveClaim"], ["AVAILABLE", "PARTIAL"]),
            ["PREDICTION_CAVEAT"] = new("PREDICTION_CAVEAT", "PredictionCaveat", "1.0", [], ["PredictiveClaim"], ["AVAILABLE", "PARTIAL"]),
            ["PREDICTED_SATISFACTION_CAVEAT"] = new("PREDICTED_SATISFACTION_CAVEAT", "PredictionCaveat", "1.0", [], ["PredictiveClaim"], ["AVAILABLE", "PARTIAL"]),
            ["EXECUTIVE_SUMMARY_VOLUME"] = new("EXECUTIVE_SUMMARY_VOLUME", "Observation", "1.0", ["tickets", "closed", "active", "cohortClosed", "cohortEligible", "rate"], ["FactualClaim", "DerivedClaim"], ["AVAILABLE", "PARTIAL"]),
            ["ACTIVITY_CURRENT_STATUS"] = new("ACTIVITY_CURRENT_STATUS", "Observation", "1.0", ["tickets", "closed", "active"], ["FactualClaim", "DerivedClaim"], ["AVAILABLE", "PARTIAL"]),
            ["RESOLUTION_METRIC"] = new("RESOLUTION_METRIC", "Metric", "1.0", ["average", "median", "p90", "population"], ["DerivedClaim"], ["AVAILABLE"]),
            ["SATISFACTION_OBSERVED"] = new("SATISFACTION_OBSERVED", "Observation", "1.0", ["population", "average"], ["FactualClaim", "DerivedClaim"], ["AVAILABLE"]),
            ["SATISFACTION_PREDICTED"] = new("SATISFACTION_PREDICTED", "PredictionCaveat", "1.0", ["population", "asOf"], ["PredictiveClaim"], ["AVAILABLE", "PARTIAL"]),
            ["DESCRIPTIVE_SCOPE"] = new("DESCRIPTIVE_SCOPE", "Interpretation", "1.0", ["scope"], ["FactualClaim"], ["AVAILABLE", "PARTIAL"]),
            ["WORKLOAD_SCOPE"] = new("WORKLOAD_SCOPE", "Distribution", "1.0", ["scope", "topAgents", "population"], ["FactualClaim"], ["AVAILABLE", "PARTIAL"]),
            ["TOPSIS_SCOPE"] = new("TOPSIS_SCOPE", "Interpretation", "1.0", ["eligible"], ["FactualClaim", "DerivedClaim"], ["AVAILABLE", "PARTIAL"]),
            ["GATED_FINDING"] = new("GATED_FINDING", "Qualification", "1.0", ["count"], ["FactualClaim"], ["AVAILABLE", "PARTIAL"]),
            ["FINDING_STATEMENT"] = new("FINDING_STATEMENT", "Observation", "1.0", ["statement"], ["FactualClaim"], ["AVAILABLE", "PARTIAL"]),
            ["FINDING_DETAIL"] = new("FINDING_DETAIL", "Finding", "1.1", [], ["FactualClaim", "DerivedClaim", "PredictiveClaim"], ["AVAILABLE", "PARTIAL"]),
            ["GATED_ACTION_PLAN"] = new("GATED_ACTION_PLAN", "Limitation", "1.0", ["count"], ["FactualClaim"], ["AVAILABLE", "PARTIAL"]),
            ["METHODOLOGY_SCOPE"] = new("METHODOLOGY_SCOPE", "Limitation", "1.0", ["from", "to", "timezone", "predictiveScope", "satisfactionPredictiveScope", "predictiveAsOf", "limitations"], ["FactualClaim"], ["AVAILABLE", "PARTIAL"])
            ,["SECTION_ANALYSIS"] = new("SECTION_ANALYSIS", "Analysis", "1.0", ["text"], ["FactualClaim", "DerivedClaim", "PredictiveClaim"], ["AVAILABLE", "PARTIAL"])
            ,["PRIMARY_FACT"] = new("PRIMARY_FACT", "PrimaryFact", "1.0", ["subject", "value"], ["FactualClaim", "DerivedClaim", "PredictiveClaim"], ["AVAILABLE", "PARTIAL"])
            ,["COMPARISON"] = new("COMPARISON", "Comparison", "1.0", ["subject", "value"], ["DerivedClaim"], ["AVAILABLE", "PARTIAL"])
            ,["INTERPRETATION"] = new("INTERPRETATION", "Interpretation", "1.0", ["text"], ["FactualClaim", "DerivedClaim", "PredictiveClaim"], ["AVAILABLE", "PARTIAL"])
            ,["QUALIFICATION"] = new("QUALIFICATION", "Qualification", "1.0", ["text"], ["FactualClaim", "DerivedClaim", "PredictiveClaim"], ["AVAILABLE", "PARTIAL"])
            ,["LIMITATION"] = new("LIMITATION", "Limitation", "1.0", ["text"], ["FactualClaim", "DerivedClaim", "PredictiveClaim"], ["AVAILABLE", "PARTIAL"])
            ,["EVIDENCE_SUMMARY"] = new("EVIDENCE_SUMMARY", "Evidence", "1.0", ["text"], ["FactualClaim", "DerivedClaim", "PredictiveClaim"], ["AVAILABLE", "PARTIAL"])
            ,["RECOMMENDATION"] = new("RECOMMENDATION", "Recommendation", "1.0", ["text"], ["FactualClaim"], ["AVAILABLE", "PARTIAL"])
            ,["ACTION_RATIONALE"] = new("ACTION_RATIONALE", "Action", "1.0", ["text"], ["FactualClaim"], ["AVAILABLE", "PARTIAL"])
        };

    public NarrativeTemplate Get(string templateId) =>
        _templates.TryGetValue(templateId, out var template)
            ? template
            : throw new InvalidOperationException($"Narrative template '{templateId}' is not registered.");

    public bool TryGet(string templateId, out NarrativeTemplate template) =>
        _templates.TryGetValue(templateId, out template!);
}
