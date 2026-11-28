namespace SmartTickets.Core.Narrative;

public enum ProjectPolicyEvaluationStatus
{
    Resolved,
    InsufficientData,
    NotAuthorized,
    NotApplicable
}

public sealed record ProjectPolicyThresholdResult(
    ProjectPolicyEvaluationStatus Status,
    string Reason,
    decimal? Value,
    decimal Threshold,
    string PolicyId);

/// <summary>
/// Small, deterministic gate shared by the v1 policy rules.  It does not
/// coerce missing values, predicted values, or derived values into observed
/// values.
/// </summary>
public static class ProjectPolicyThresholds
{
    public static ProjectPolicyThresholdResult Evaluate(
        NarrativeFact fact,
        string policyId,
        decimal threshold,
        DataNature requiredNature = DataNature.Observed,
        bool requireProvenance = false,
        bool inclusive = true)
    {
        ArgumentNullException.ThrowIfNull(fact);
        ArgumentException.ThrowIfNullOrWhiteSpace(policyId);

        if (fact.Availability is AvailabilityState.InsufficientData
            or AvailabilityState.NotAvailable
            or AvailabilityState.NotApplicable)
        {
            return Result(ProjectPolicyEvaluationStatus.InsufficientData, "INSUFFICIENT_DATA");
        }

        if (fact.Availability != AvailabilityState.Available || fact.Value is null)
            return Result(ProjectPolicyEvaluationStatus.NotAuthorized, "FACT_NOT_PUBLISHABLE");

        if (fact.DataNature != requiredNature)
            return Result(ProjectPolicyEvaluationStatus.NotAuthorized, "DATA_NATURE_MISMATCH");

        if (requireProvenance &&
            (fact.Provenance.SourceFactIds.Count == 0 ||
             (fact.DataNature == DataNature.Derived &&
              string.IsNullOrWhiteSpace(fact.Provenance.DerivationRuleId))))
        {
            return Result(ProjectPolicyEvaluationStatus.NotAuthorized, "PROVENANCE_REQUIRED");
        }

        if (!TryDecimal(fact.Value, out var value))
            return Result(ProjectPolicyEvaluationStatus.NotAuthorized, "VALUE_NOT_NUMERIC");

        var passed = inclusive ? value >= threshold : value > threshold;
        return Result(
            passed ? ProjectPolicyEvaluationStatus.Resolved : ProjectPolicyEvaluationStatus.NotApplicable,
            passed ? "THRESHOLD_MET" : "THRESHOLD_NOT_MET",
            value);

        ProjectPolicyThresholdResult Result(
            ProjectPolicyEvaluationStatus status,
            string reason,
            decimal? value = null) =>
            new(status, reason, value, threshold, policyId);
    }

    private static bool TryDecimal(object value, out decimal result)
    {
        switch (value)
        {
            case decimal number:
                result = number;
                return true;
            case double number when !double.IsNaN(number) && !double.IsInfinity(number):
                result = (decimal)number;
                return true;
            case float number when !float.IsNaN(number) && !float.IsInfinity(number):
                result = (decimal)number;
                return true;
            case byte number:
                result = number;
                return true;
            case short number:
                result = number;
                return true;
            case int number:
                result = number;
                return true;
            case long number:
                result = number;
                return true;
            default:
                result = default;
                return false;
        }
    }
}
