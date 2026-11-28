namespace SmartTickets.Infrastructure.Services;

public sealed record NarrativeClausePlan(
    string ClauseId,
    string TemplateId,
    IReadOnlyDictionary<string, string> Variables,
    string ClauseFamily = "GENERAL");

public sealed record NarrativeParagraphPlan(
    string ParagraphId,
    string SectionId,
    string ParagraphRole,
    IReadOnlyList<NarrativeClausePlan> OrderedClauses,
    string? PrimaryFact,
    string? ComparisonFact,
    string? InterpretationFact,
    string? Qualification,
    string? Recommendation,
    string? Limitation,
    IReadOnlyCollection<string> EvidenceReferences,
    string DataNature,
    string SemanticState,
    string Version = "1.0");

public interface INarrativeParagraphPlanner
{
    NarrativeParagraphPlan Plan(
        string sectionId,
        string paragraphRole,
        string templateId,
        IReadOnlyDictionary<string, string> variables,
        IReadOnlyCollection<string> evidenceReferences,
        string dataNature,
        string semanticState);

    NarrativeParagraphPlan Plan(
        string sectionId,
        string paragraphRole,
        IReadOnlyList<NarrativeClausePlan> orderedClauses,
        IReadOnlyCollection<string> evidenceReferences,
        string dataNature,
        string semanticState);
}

public sealed class NarrativeParagraphPlanner : INarrativeParagraphPlanner
{
    public NarrativeParagraphPlan Plan(
        string sectionId,
        string paragraphRole,
        string templateId,
        IReadOnlyDictionary<string, string> variables,
        IReadOnlyCollection<string> evidenceReferences,
        string dataNature,
        string semanticState)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(paragraphRole);
        ArgumentException.ThrowIfNullOrWhiteSpace(templateId);
        ArgumentNullException.ThrowIfNull(variables);
        ArgumentNullException.ThrowIfNull(evidenceReferences);
        return Plan(
            sectionId,
            paragraphRole,
            [new NarrativeClausePlan(templateId, templateId, variables)],
            evidenceReferences,
            dataNature,
            semanticState);
    }

    public NarrativeParagraphPlan Plan(
        string sectionId,
        string paragraphRole,
        IReadOnlyList<NarrativeClausePlan> orderedClauses,
        IReadOnlyCollection<string> evidenceReferences,
        string dataNature,
        string semanticState)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(paragraphRole);
        ArgumentNullException.ThrowIfNull(orderedClauses);
        ArgumentNullException.ThrowIfNull(evidenceReferences);
        var sourceKey = evidenceReferences.FirstOrDefault(id => !string.IsNullOrWhiteSpace(id));
        var paragraphId = string.IsNullOrWhiteSpace(sourceKey)
            ? $"{sectionId}.{paragraphRole}"
            : $"{sectionId}.{paragraphRole}.{sourceKey}";
        var variables = orderedClauses.FirstOrDefault()?.Variables ?? new Dictionary<string, string>();
        var primaryFact = variables.TryGetValue("risk", out var risk)
            ? risk
            : variables.TryGetValue("value", out var value)
            ? value
            : variables.TryGetValue("statement", out var statement) ? statement : null;

        var selectedClauses = orderedClauses
            .Where(clause => !string.IsNullOrWhiteSpace(clause.TemplateId))
            .GroupBy(clause => string.IsNullOrWhiteSpace(clause.ClauseFamily)
                ? clause.TemplateId
                : clause.ClauseFamily, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();
        return new NarrativeParagraphPlan(
            paragraphId,
            sectionId,
            paragraphRole,
            selectedClauses.Select((clause, index) => clause with
            {
                ClauseId = $"{paragraphId}.clause.{index + 1}"
            }).ToList(),
            primaryFact,
            variables.TryGetValue("comparison", out var comparison) ? comparison : null,
            variables.TryGetValue("interpretation", out var interpretation) ? interpretation : null,
            variables.TryGetValue("qualification", out var qualification) ? qualification : null,
            variables.TryGetValue("recommendation", out var recommendation) ? recommendation : null,
            variables.TryGetValue("limitation", out var limitation) ? limitation : null,
            evidenceReferences,
            dataNature,
            semanticState);
    }
}
