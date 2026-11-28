using SmartTickets.Core.Enums;

namespace SmartTickets.ML.Training;

public enum SlaRiskDatasetSplit
{
    Train,
    Validation,
    FinalTest
}

public static class SlaRiskDatasetContract
{
    public const string ObservationType = "UNCLOSED_AT_ASOF";
    public const string FeatureContractVersion = "CURRENT_STATE_2_PIT";
    public static readonly decimal[] Landmarks = [0.10m, 0.20m, 0.30m, 0.40m, 0.50m, 0.60m, 0.70m, 0.80m, 0.90m];

    public const string StructuralBusinessInvariant =
        "The project accepts this property as stable for the ticket lifetime; no effective-dated SQL history is claimed.";

    public static readonly IReadOnlyList<SlaRiskFeatureProvenance> FeatureProvenance =
    [
        new("CategorieIdEncoded", "Tickets.CategorieId", "Value assigned at ticket creation; stable for ticket lifetime.", StructuralBusinessInvariant, "NO"),
        new("Priorite", "Tickets.Priorite", "Value assigned at ticket creation; stable for ticket lifetime.", StructuralBusinessInvariant, "NO"),
        new("CompanyIdEncoded", "Tickets.ClientId", "Company relation assigned at ticket creation; stable for ticket lifetime.", StructuralBusinessInvariant, "NO"),
        new("InterventionIdEncoded", "Tickets.InterventionId", "Intervention relation assigned at ticket creation; stable for ticket lifetime.", StructuralBusinessInvariant, "NO"),
        new("JourSemaineSin", "Tickets.DateCreation", "Derived from immutable ticket creation timestamp.", "EVENT_TIMESTAMP", "NO"),
        new("JourSemaineCos", "Tickets.DateCreation", "Derived from immutable ticket creation timestamp.", "EVENT_TIMESTAMP", "NO"),
        new("MoisSin", "Tickets.DateCreation", "Derived from immutable ticket creation timestamp.", "EVENT_TIMESTAMP", "NO"),
        new("MoisCos", "Tickets.DateCreation", "Derived from immutable ticket creation timestamp.", "EVENT_TIMESTAMP", "NO"),
        new("HeureSin", "Tickets.DateCreation", "Derived from immutable ticket creation timestamp.", "EVENT_TIMESTAMP", "NO"),
        new("HeureCos", "Tickets.DateCreation", "Derived from immutable ticket creation timestamp.", "EVENT_TIMESTAMP", "NO"),
        new("AgentVelocity", "AgentMetricsCalculator: Tickets.DateCreation, DateFermeture", "Count principal-agent tickets created at or before AsOf and closed in [AsOf-28 days, AsOf], divided by 4.", "EVENT_TIME_FILTERED; agent assignment stable by business invariant.", "NO"),
        new("AgentOpenTickets", "AgentMetricsCalculator: Tickets.DateCreation, DateFermeture", "Count principal-agent tickets created at or before AsOf with DateFermeture null or later than AsOf; current status is not read.", "EVENT_TIME_FILTERED; agent assignment stable by business invariant.", "NO"),
        new("AgentAvgResolutionMin", "AgentMetricsCalculator: Tickets.DateCreation, DateFermeture, DureeReelleMinutes", "Mean positive duration for tickets created at or before AsOf and closed at or before AsOf; current ticket excluded.", "EVENT_TIME_FILTERED; duration used only after closure event at or before AsOf.", "NO"),
        new("AgentExperience", "AgentMetricsCalculator: Tickets.DateCreation, DateFermeture", "Count principal-agent tickets created at or before AsOf and closed at or before AsOf.", "EVENT_TIME_FILTERED; agent assignment stable by business invariant.", "NO"),
        new("CollaborateursVelocity", "CollaboratorMetricsProvider + AgentMetricsCalculator", "Mean per-agent AgentVelocity over current TicketCollaborateurs.AgentId links; each ticket event is filtered at the supplied AsOf.", "EVENT_TIME_FILTERED; collaborator membership stable by business invariant.", "NO"),
        new("CollaborateursAvgResolutionMin", "CollaboratorMetricsProvider + AgentMetricsCalculator", "Mean per-agent AgentAvgResolutionMin over current TicketCollaborateurs.AgentId links; closure and creation must be at or before AsOf.", "EVENT_TIME_FILTERED; collaborator membership stable by business invariant.", "NO"),
        new("CollaborateursOpenTickets", "CollaboratorMetricsProvider + AgentMetricsCalculator", "Mean per-agent AgentOpenTickets over current TicketCollaborateurs.AgentId links; creation at or before AsOf and closure null or after AsOf.", "EVENT_TIME_FILTERED; collaborator membership stable by business invariant.", "NO"),
        new("CollaborateursExperience", "CollaboratorMetricsProvider + AgentMetricsCalculator", "Mean per-agent AgentExperience over current TicketCollaborateurs.AgentId links; closure and creation must be at or before AsOf.", "EVENT_TIME_FILTERED; collaborator membership stable by business invariant.", "NO"),
        new("NbCollaborateurs", "TicketCollaborateurs.AgentId", "Distinct current collaborator links for the ticket; membership is accepted stable for ticket lifetime.", StructuralBusinessInvariant, "NO"),
        new("AgeMinutes", "FeatureCalculator: AsOf - Tickets.DateCreation", "Computed using the observation's explicitly supplied AsOf.", "COMPUTED_AT_ASOF", "NO"),
        new("ElapsedSlaRatio", "FeatureCalculator: AsOf, Tickets.DateCreation, Companies.MaxHeuresTraitementTicket", "AgeMinutes / (fixed-by-Company SLA hours * 60), using the observation's explicitly supplied AsOf.", "COMPUTED_AT_ASOF; Company SLA fixed by business invariant.", "NO"),
        new("RemainingSlaMinutes", "FeatureCalculator: AsOf, Tickets.DateCreation, Companies.MaxHeuresTraitementTicket", "SLA hours * 60 - AgeMinutes, using the observation's explicitly supplied AsOf.", "COMPUTED_AT_ASOF; Company SLA fixed by business invariant.", "NO"),
        new("MaxHeuresTraitementTicket", "Companies.MaxHeuresTraitementTicket", "Current Company value accepted as fixed for the Company; no synthetic history is used.", StructuralBusinessInvariant, "NO")
    ];

    public static readonly string[] ExcludedUnprovableFeatures =
    [
        "CollaborateursTempsPasseMoyen"
    ];

    public static readonly string[] BusinessInvariantFeatures =
    [
        "CategorieIdEncoded",
        "Priorite",
        "CompanyIdEncoded",
        "InterventionIdEncoded",
        "AgentVelocity",
        "AgentOpenTickets",
        "AgentAvgResolutionMin",
        "AgentExperience",
        "CollaborateursVelocity",
        "CollaborateursAvgResolutionMin",
        "CollaborateursOpenTickets",
        "CollaborateursExperience",
        "NbCollaborateurs",
        "ElapsedSlaRatio",
        "RemainingSlaMinutes",
        "MaxHeuresTraitementTicket"
    ];

    public static bool IsEligibleClosedTicket(
        TicketStatus status,
        DateTime? dateFermeture,
        double? dureeReelleMinutes,
        bool companyExists,
        decimal? maxHeuresTraitementTicket)
        => status == TicketStatus.Clos
           && dateFermeture.HasValue
           && dureeReelleMinutes is > 0
           && companyExists
           && maxHeuresTraitementTicket is > 0;

    public static readonly string[] ProhibitedFeatureNames =
    [
        "DateFermeture",
        "DureeReelleMinutes",
        "FutureBreach",
        "EventualBreach",
        "Statut",
        "Label",
        "SampleWeight",
        "AsOf",
        "LandmarkPct",
        "DatasetSplit",
        "ObservationType"
    ];

    public static readonly string[] ExcludedFeatureNames =
    [
        "CollaborateursTempsPasseMoyen",
        "AgentTypeEncoded",
        "AgentRating",
        "CollaborateursCoutHoraireMoyen",
        "CollaborateursRatingMoyen",
        "CollaborateursSeniorRatio",
        "DureeEstimeeMinutes",
        "CoutHoraireAgent",
        "PrixForfaitaire",
        "SecteurEntreprise"
    ];

    public static void EnsureAllowedFeatureNames(IEnumerable<string> featureNames)
    {
        ArgumentNullException.ThrowIfNull(featureNames);
        var names = featureNames.ToArray();
        var forbiddenNames = ProhibitedFeatureNames
            .Concat(ExcludedFeatureNames)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var forbidden = names.FirstOrDefault(name => forbiddenNames.Contains(name));
        if (forbidden is not null)
        {
            throw new InvalidOperationException(
                $"SlaRisk Current-State feature contract rejects forbidden or excluded feature '{forbidden}'.");
        }

        var duplicate = names
            .GroupBy(name => name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            throw new InvalidOperationException(
                $"SlaRisk Current-State feature contract contains duplicate feature '{duplicate.Key}'.");
        }
    }

    public static void EnsureCompleteProvenance(IReadOnlyCollection<string> featureNames)
    {
        ArgumentNullException.ThrowIfNull(featureNames);
        var provenanceNames = FeatureProvenance
            .Select(feature => feature.Name)
            .ToHashSet(StringComparer.Ordinal);
        var missing = featureNames.Where(name => !provenanceNames.Contains(name)).ToArray();
        var extra = provenanceNames.Where(name => !featureNames.Contains(name, StringComparer.Ordinal)).ToArray();
        if (missing.Length > 0 || extra.Length > 0)
        {
            throw new InvalidOperationException(
                $"SlaRisk feature provenance differs from the canonical feature list. "
                + $"Missing: [{string.Join(", ", missing)}]; extra: [{string.Join(", ", extra)}].");
        }

        var incomplete = FeatureProvenance.FirstOrDefault(feature =>
            string.IsNullOrWhiteSpace(feature.Source)
            || string.IsNullOrWhiteSpace(feature.AsOfRule)
            || string.IsNullOrWhiteSpace(feature.HistoricalAvailability)
            || !string.Equals(feature.TargetDependency, "NO", StringComparison.Ordinal)
            || !string.Equals(feature.Status, "VERIFIED_ASOF_SAFE", StringComparison.Ordinal));
        if (incomplete is not null)
        {
            throw new InvalidOperationException(
                $"SlaRisk feature '{incomplete.Name}' has incomplete or unverified point-in-time provenance.");
        }
    }

}

public sealed record SlaRiskFeatureProvenance(
    string Name,
    string Source,
    string AsOfRule,
    string HistoricalAvailability,
    string TargetDependency,
    string Status = "VERIFIED_ASOF_SAFE");
