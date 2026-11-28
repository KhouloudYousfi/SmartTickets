using System.Text.RegularExpressions;

namespace SmartTickets.ML.Provenance;

public sealed record SemanticAuditFinding(
    string Pattern,
    string Description,
    string? FileName = null,
    int LineNumber = 0);

public sealed record SemanticAuditScanResult(
    string Status,
    IReadOnlyList<SemanticAuditFinding> Findings);

public static partial class SemanticAuditScanner
{
    private static readonly (string Pattern, string Description)[] ForbiddenPatterns =
    [
        (@"Gate\s*->\s*Evidence", "Gate-to-Evidence dependency detected."),
        (@"Evidence\s*->\s*Gate", "Evidence-to-Gate dependency detected."),
        (@"bool\s*(?:\|\||&&).*PASS|(?:\bbool\b.*\bPASS\b)", "Boolean pass shortcut detected."),
        (@"(?<!\w)PASS(?!\w).*?(?<!\w)READY(?!\w)|(?<!\w)READY(?!\w).*?(?<!\w)PASS(?!\w)", "Hardcoded PASS/READY coupling detected."),
        ("ValueFromProduction|ValueFromAudit", "Production/audit same-source confusion detected."),
        (@"GetFeatureNames\s*\(\)", "Feature names used as schema authority."),
        ("SlotNames", "SlotNames-only schema authority detected."),
        (@"providerIds\s*=\s*canonicalIds", "Canonical ID aliasing detected."),
        (@"Count\s*>\s*0|Count\s*==\s*0", "Count-only proof is not allowed."),
        (@"File\.Exists", "File.Exists-only proof is not allowed."),
        (@"System\.DateTime\.UtcNow|DateTime\.UtcNow", "UtcNow fallback PIT logic is forbidden."),
        (@"null\s*\?\?\s*0|null\s*\?\?\s*false", "Null-to-default value conversion detected."),
        (@"historical\s*->\s*current|historical.*current|current.*historical", "Historical-to-current authority shortcut detected."),
        (@"archive\s*->\s*authority|manifest\s*->\s*authority|diagnostic\s*->\s*authority", "Archive/manifest/diagnostic authority shortcut detected."),
        (@"local\s+sample\s*[-_ ]?weight|ApplyTrainOnlySampleWeightsLocal|ApplySlaRiskTrainOnlySampleWeightsLocal", "Duplicate local sample-weight logic detected."),
        (@"new\s+MlOptions\s*\(\)", "New MlOptions used as a silent authority fallback."),
        (@"latest|newest|LastWriteTime", "Latest/newest/timestamp authority shortcut detected.")
    ];

    public static string Scan(string sourceText, string? fileName = null)
        => ScanDetailed(sourceText, fileName).Status;

    public static SemanticAuditScanResult ScanDetailed(string sourceText, string? fileName = null)
    {
        if (string.IsNullOrWhiteSpace(sourceText))
        {
            return new SemanticAuditScanResult(
                "FAIL_WITH_EXACT_FINDINGS",
                [new SemanticAuditFinding("empty source", "Empty source cannot qualify as a scientific pass.", fileName)]);
        }

        var findings = new List<SemanticAuditFinding>();
        foreach (var (pattern, description) in ForbiddenPatterns)
        {
            foreach (Match match in Regex.Matches(sourceText, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                var lineNumber = 1 + sourceText.Substring(0, match.Index).Count(c => c == '\n');
                findings.Add(new SemanticAuditFinding(pattern, description, fileName, lineNumber));
            }
        }

        return findings.Count == 0
            ? new SemanticAuditScanResult("PASS", Array.Empty<SemanticAuditFinding>())
            : new SemanticAuditScanResult("FAIL_WITH_EXACT_FINDINGS", findings);
    }
}
