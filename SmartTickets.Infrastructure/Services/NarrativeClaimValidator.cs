using SmartTickets.Core.DTOs.Report;

namespace SmartTickets.Infrastructure.Services;

public sealed class NarrativeClaimValidator
{
    public bool IsAllowed(
        NarrativeTemplate template,
        string claimType,
        string status,
        string dataNature,
        IReadOnlyCollection<string> evidenceIds)
    {
        if (!template.AllowedClaims.Contains(claimType, StringComparer.Ordinal))
            return false;

        var resolvedStatus = string.IsNullOrWhiteSpace(status) ? "NOT_AVAILABLE" : status.Trim();
        var requiredStates = template.RequiredStates ?? [];
        var hasEvidence = evidenceIds.Count > 0;

        if (claimType == "PredictiveClaim" && !string.Equals(dataNature, "PREDICTED", StringComparison.OrdinalIgnoreCase))
            return false;
        if (claimType == "DerivedClaim" && !string.Equals(dataNature, "DERIVED", StringComparison.OrdinalIgnoreCase))
            return false;

        if (requiredStates.Count > 0 && requiredStates.Contains(resolvedStatus, StringComparer.OrdinalIgnoreCase))
            return true;

        if (requiredStates.Count > 0 && resolvedStatus is "AVAILABLE" or "PARTIAL" or "NOT_AVAILABLE" or "INSUFFICIENT_DATA" or "FAILED")
        {
            if (resolvedStatus is "AVAILABLE" or "PARTIAL")
                return hasEvidence || resolvedStatus == "PARTIAL";

            if (resolvedStatus is "NOT_AVAILABLE" or "INSUFFICIENT_DATA" or "FAILED")
                return true;
        }

        if (resolvedStatus == "NOT_AUTHORIZED")
            return hasEvidence == false;

        return hasEvidence || resolvedStatus is "NOT_AVAILABLE" or "INSUFFICIENT_DATA" or "FAILED";
    }

    public void EnsureRenderable(ReportNarrativeBlockDto block, NarrativeTemplate template)
    {
        if (!IsAllowed(template, block.ClaimType, block.Status, block.DataNature, block.EvidenceReferences))
            throw new InvalidOperationException($"Narrative block '{block.BlockId}' exceeds its claim evidence.");
    }
}
