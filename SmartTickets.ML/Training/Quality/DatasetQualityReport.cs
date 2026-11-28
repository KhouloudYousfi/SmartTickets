namespace SmartTickets.ML.Training.Quality;

/// <summary>
/// Statut de validation d'un dataset.<br/>
/// - Pass : le dataset est acceptable pour l'entrainement.<br/>
/// - Warning : le dataset est utilisable mais doit faire l'objet d'un signalement.<br/>
/// - Blocked : l'entrainement doit etre bloque pour eviter un apprentissage inutile ou dangereux.
/// </summary>
public enum DatasetQualityStatus
{
    Pass,
    Warning,
    Blocked
}

/// <summary>
/// Rapport structuré produit par le service DatasetQualityService.
/// Permet de cartographier les anomalies de qualité avant l'entraînement.
/// </summary>
public record DatasetQualityReport
{
    /// <summary>
    /// Nom du modele cible.
    /// </summary>
    public string ModelName { get; init; } = string.Empty;

    /// <summary>
    /// Nombre total de lignes analysees.
    /// </summary>
    public long SampleCount { get; init; }

    /// <summary>
    /// Fraction de lignes dupliquées (rows identiques) dans le dataset.
    /// </summary>
    public double DuplicateRatio { get; init; }

    /// <summary>
    /// Taux de valeurs nulles ou manquantes par colonne.
    /// </summary>
    public Dictionary<string, double> NullRatiosByColumn { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Taux de positives pour une colonne label binaire si applicable.
    /// </summary>
    public double? PositiveLabelRatio { get; init; }

    /// <summary>
    /// Liste des warnings de qualité constatés.
    /// </summary>
    public List<string> Warnings { get; init; } = new();

    /// <summary>
    /// Liste des blocages de qualité devant faire tomber l'entrainement.
    /// </summary>
    public List<string> BlockingIssues { get; init; } = new();

    /// <summary>
    /// Statistiques des features numériques calculées sur le dataset.
    /// Clef : nom de la propriété/feature. Valeur : statistiques descriptives.
    /// </summary>
    public Dictionary<string, FeatureStatisticsEntry> FeatureStatistics { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Empreinte SHA-256 du dataset materialise dans l'ordre d'analyse.
    /// </summary>
    public string DatasetFingerprint { get; init; } = string.Empty;

    /// <summary>
    /// Status global d'analyse du dataset.
    /// </summary>
    public DatasetQualityStatus Status => BlockingIssues.Count > 0
        ? DatasetQualityStatus.Blocked
        : Warnings.Count > 0
            ? DatasetQualityStatus.Warning
            : DatasetQualityStatus.Pass;
}
