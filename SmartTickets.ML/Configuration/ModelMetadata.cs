using SmartTickets.ML.Training.Quality;
using SmartTickets.ML.Training.Evaluation;
using SmartTickets.ML.Training;

namespace SmartTickets.ML.Configuration;

/// <summary>
/// Metadonnees runtime d'un modele ML entrainé.
/// Persistees en memoire par IModelProvider, exposees par le HealthController.
/// </summary>
public record ModelMetadata
{
    public string? TrainingRunId { get; init; }
    public string? TrainingBatchId { get; init; }
    public string TrainingExecutionStatus { get; init; } = "NOT_STARTED";
    public string EvaluationStatus { get; init; } = "NOT_EVALUATED";
    public string ModelQualityGateStatus { get; init; } = "NOT_ASSESSED";
    public TrainingLifecycle? Lifecycle { get; init; }
    public TrainingDecision? Decision { get; init; }
    public TrainingDatasetProvenance? DatasetProvenance { get; init; }
    /// <summary>
    /// Nom unique du modele (ex: "Resolution", "SlaRisk", "Anomaly", "Satisfaction").
    /// </summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// Nom de l'algorithme ML.NET utilise.
    /// </summary>
    public string Algorithm { get; init; } = string.Empty;

    /// <summary>
    /// Indique si le modele est actuellement charge en memoire.
    /// </summary>
    public bool IsLoaded { get; init; }

    /// <summary>
    /// Date et heure du dernier entrainement.
    /// </summary>
    public DateTime? TrainedOn { get; init; }

    /// <summary>
    /// Date et heure du dernier chargement en memoire.
    /// </summary>
    public DateTime? LoadedAt { get; init; }

    /// <summary>
    /// Nombre d'exemples reellement utilises pour l'entrainement de ce modele.
    /// Peut differer du nombre total de tickets dans la base selon le modele
    /// (ex: temps de resolution = tickets clos, satisfaction = tickets avec note).
    /// </summary>
    public int TrainingSamples { get; init; }

    /// <summary>
    /// Identite de run entrainement pour l'artefact courant. La provenance la plus fiable
    /// est une valeur explicite d'execution, pas un nom de fichier ou un timestamp disque.
    /// </summary>
    public string? FinalTrainingRunId { get; init; }

    /// <summary>
    /// True si le run correspond a un historique/superseded et ne doit pas etre utilise pour l'evaluation actuelle.
    /// </summary>
    public bool Historical { get; init; }

    /// <summary>
    /// True si le run a ete remplace par un run plus recent et doit etre traite comme stale.
    /// </summary>
    public bool Superseded { get; init; }

    /// <summary>
    /// Identite du run autoritatif qui a supersede le present artefact si applicable.
    /// </summary>
    public string? SupersededByFinalTrainingRunId { get; init; }

    /// <summary>
    /// Ensemble mis en evidence pour la validation de developpement. Le protocole courant
    /// utilise explicitement Validation comme unique ensemble de developpement.
    /// </summary>
    public string EvaluationSet { get; init; } = "Validation";

    /// <summary>
    /// Nombre d'echantillons utilises pour l'evaluation de developpement sur Validation.
    /// </summary>
    public int ValidationSamples { get; init; }

    /// <summary>
    /// Nombre d'echantillons reserves au holdout FinalTest. Le final test reste verrouille et non-evalue.
    /// </summary>
    public int FinalTestSamples { get; init; }

    /// <summary>
    /// True quand le FinalTest n'a pas été utilisé pour l'entraînement ou la validation.
    /// </summary>
    public bool FinalTestUsedForTraining { get; init; }

    /// <summary>
    /// True quand le FinalTest a été utilisé comme soutien de validation ; ce protocole l'interdit.
    /// </summary>
    public bool FinalTestUsedForValidation { get; init; }

    /// <summary>
    /// True quand le FinalTest a été utilisé pour la sélection d'artefact ; ce protocole l'interdit.
    /// </summary>
    public bool FinalTestUsedForSelection { get; init; }

    /// <summary>
    /// True quand le FinalTest a été utilisé pour le réglage ; ce protocole l'interdit.
    /// </summary>
    public bool FinalTestUsedForTuning { get; init; }

    /// <summary>
    /// True quand le FinalTest a été utilisé pour la calibration ; ce protocole l'interdit.
    /// </summary>
    public bool FinalTestUsedForCalibration { get; init; }

    /// <summary>
    /// LEGACY LIFECYCLE METADATA.
    /// Ces valeurs de provenance sont conservées uniquement pour la compatibilité avec les artefacts
    /// historiques déjà générés. Elles ne constituent pas un gate de runtime actif dans le workflow
    /// simplifié TRAIN → VALIDATE → DEPLOY → RUN → MONITOR et doivent être nettoyées dans une future
    /// migration de contrat metadata séparée.
    /// </summary>
    public string FinalTestStatus { get; init; } = TrainingRunStatuses.FinalTestLockedNotEvaluated;

    /// <summary>
    /// Le protocole courant autorise uniquement la validation de développement sur Validation.
    /// </summary>
    public bool ValidationOnlyDevelopmentEvaluation { get; init; } = true;

    /// <summary>
    /// Parametres d'entraînement réellement utilisés pour construire le modèle courant.
    /// </summary>
    public Dictionary<string, object> TrainingConfiguration { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Séed de division appliqué à la split. Le protocole chronologique n'utilise pas de randomisation.
    /// </summary>
    public bool SplitRandomization { get; init; }

    /// <summary>
    /// Seed de split, lorsqu'il existe. Le protocole actuel n'utilise pas de random split.
    /// </summary>
    public string SplitSeed { get; init; } = "NOT_USED";

    /// <summary>
    /// Seed MLContext configure au niveau du contexte global. Ce n'est pas le seed du trainer.
    /// </summary>
    public int? MlContextRandomSeed { get; init; }

    /// <summary>
    /// Seed de training explicitement configuré. L'absence de seed trainer explicite est un état valide.
    /// </summary>
    public string TrainingRandomSeed { get; init; } = "NOT_EXPLICITLY_CONFIGURED";

    /// <summary>
    /// Preuve de la source du seed de training. Le seed MLContext n'est pas un seed trainer.
    /// </summary>
    public string TrainerSeedEvidence { get; init; } = "MLContext seed is not the trainer seed; no trainer-level seed is explicitly configured.";

    /// <summary>
    /// Rapport d'evaluation genere lors du dernier entrainement.
    /// </summary>
    public TrainingReport? Report { get; init; }

    /// <summary>
    /// Chemin du fichier du modele (.zip) sur le disque.
    /// Relatif au repertoire de l'application pour la portabilite.
    /// </summary>
    public string ModelPath { get; init; } = string.Empty;

    /// <summary>
    /// Taille du fichier .zip en octets.
    /// </summary>
    public long FileSizeBytes { get; init; }

    /// <summary>
    /// Hash SHA256 du fichier .zip pour l'integrite.
    /// </summary>
    public string FileHashSha256 { get; init; } = string.Empty;

    /// <summary>
    /// SHA256 canonique des metadonnees (OPTION_B_CANONICAL_JSON_EXCLUDING_METADATA_SHA256).
    /// Calcul et verification doivent etre effectues par le generateur de metadonnees en production.
    /// </summary>
    public string? MetadataSHA256 { get; init; }

    /// <summary>
    /// Version du modele (incrementee a chaque re-entrainement).
    /// </summary>
    public int Version { get; init; } = 1;

    /// <summary>
    /// Version du schema des features utilise pour entrainer/charger ce modele.
    /// </summary>
    public int FeatureSchemaVersion { get; init; }

    public string? ModelInputContractHash { get; init; }

    /// <summary>
    /// Noms ordonnes des features finales exposees au trainer.
    /// </summary>
    public IReadOnlyList<string> FeatureNames { get; init; } = Array.Empty<string>();

    public int FeatureCount { get; init; }
    public string? TrainingSourceGitHead { get; init; }
    public string? TrainingSourceGitBranch { get; init; }
    public bool? TrainingSourceDirty { get; init; }
    public string? TrainingSourceFilesSha256 { get; init; }
    public string? TrainingSourceFileParityStatus { get; init; }
    public int? TrainingSourceExpectedFileCount { get; init; }
    public int? TrainingSourceVerifiedFileCount { get; init; }
    public string? TrainingSourceSnapshotPath { get; init; }
    public string? TrainingSourceSnapshotSha256 { get; init; }
    public DateTimeOffset? TrainingSourceSnapshotTimestampUtc { get; init; }
    public string? TrainingSourceSnapshotStatus { get; init; }
    public string? TrainingSourceSnapshotGitHead { get; init; }
    public string? TrainingSourceSnapshotGitBranch { get; init; }
    public bool? TrainingSourceSnapshotDirty { get; init; }

    /// <summary>
    /// Statistiques d'inference collectees au runtime.
    /// </summary>
    public InferenceStats InferenceStats { get; init; } = new();

    public string RuntimeCanonicalArtifact { get; init; } = string.Empty;
    public string ArtifactSource { get; init; } = string.Empty;
    public string ChampionStatus { get; init; } = "UNKNOWN";
    public string ProductionPromotionStatus { get; init; } = "UNKNOWN";
    public string CertificationStatus { get; init; } = "UNKNOWN";
    public double? DecisionThreshold { get; init; }
    public string ThresholdCalibrationDataset { get; init; } = "NOT_AVAILABLE";
    public string ThresholdCalibrationProtocol { get; init; } = "NOT_AVAILABLE";
}

/// <summary>
/// Rapport d'evaluation genere automatiquement apres chaque entrainement.
/// </summary>
public record TrainingReport
{
    public string? TrainingRunId { get; init; }
    public string? TrainingBatchId { get; init; }
    public string TrainingExecutionStatus { get; init; } = "NOT_STARTED";
    public string EvaluationStatus { get; init; } = "NOT_EVALUATED";
    public string ModelQualityGateStatus { get; init; } = "NOT_ASSESSED";
    public string ProductionPromotionStatus { get; init; } = "NOT_REQUESTED";
    public TrainingLifecycle? Lifecycle { get; init; }
    public TrainingDecision? Decision { get; init; }
    public TrainingDatasetProvenance? DatasetProvenance { get; init; }
    /// <summary>
    /// Nom du modèle associé au rapport.
    /// </summary>
    public string ModelName { get; init; } = string.Empty;

    /// <summary>
    /// Date de generation du rapport.
    /// </summary>
    public DateTime GeneratedAt { get; init; } = DateTime.UtcNow;

    /// <summary>
    /// Duree totale de l'entrainement.
    /// </summary>
    public TimeSpan TrainingDuration { get; init; }

    /// <summary>
    /// Nombre d'echantillons d'entrainement.
    /// </summary>
    public int TrainSamples { get; init; }

    /// <summary>
    /// Nombre d'echantillons de Validation / d'evaluation de developpement.
    /// Le champ legacy TestSamples est conserve uniquement pour compatibilite descendante
    /// et ne doit pas etre interprete comme FinalTest ni comme l'ensemble de validation courant.
    /// </summary>
    public int ValidationSamples { get; init; }

    /// <summary>
    /// Nombre d'echantillons reserves au holdout FinalTest. Offre une semantique explicite.
    /// </summary>
    public int FinalTestSamples { get; init; }

    /// <summary>
    /// Champ legacy conserve pour compatibilite; ne doit pas etre utilise comme source de verite
    /// pour le protocole supervisé actuel. Il peut representer Validation selon les anciens rapports.
    /// </summary>
    [Obsolete("Legacy compatibility only. Authoritative semantics use ValidationSamples/FinalTestSamples. ")]
    public int TestSamples { get; init; }

    /// <summary>
    /// Identite du run de formation qui a produit ce rapport.
    /// </summary>
    public string? FinalTrainingRunId { get; init; }

    /// <summary>
    /// Indique si le rapport est un historique et ne doit pas etre considerer comme courant.
    /// </summary>
    public bool Historical { get; init; }

    /// <summary>
    /// Indique si le rapport a ete remplace par un run plus recent.
    /// </summary>
    public bool Superseded { get; init; }

    /// <summary>
    /// Identite du run autoritaire qui a supersede celui-ci, si applicable.
    /// </summary>
    public string? SupersededByFinalTrainingRunId { get; init; }

    /// <summary>
    /// Ensemble de developpement autorise pour ce rapport.
    /// </summary>
    public string EvaluationSet { get; init; } = "Validation";

    /// <summary>
    /// Indique si le FinalTest a été utilisé pour la formation ; ce protocole l'interdit.
    /// </summary>
    public bool FinalTestUsedForTraining { get; init; }

    /// <summary>
    /// Indique si le FinalTest a été utilisé pour la validation ; ce protocole l'interdit.
    /// </summary>
    public bool FinalTestUsedForValidation { get; init; }

    /// <summary>
    /// Indique si le FinalTest a été utilisé pour la sélection du meilleur artefact ; ce protocole l'interdit.
    /// </summary>
    public bool FinalTestUsedForSelection { get; init; }

    /// <summary>
    /// Indique si le FinalTest a été utilisé pour le tuning ; ce protocole l'interdit.
    /// </summary>
    public bool FinalTestUsedForTuning { get; init; }

    /// <summary>
    /// Indique si le FinalTest a été utilisé pour la calibration ; ce protocole l'interdit.
    /// </summary>
    public bool FinalTestUsedForCalibration { get; init; }

    /// <summary>
    /// État explicite du holdout FinalTest pour le rapport courant.
    /// </summary>
    public string FinalTestStatus { get; init; } = TrainingRunStatuses.FinalTestLockedNotEvaluated;

    /// <summary>
    /// Empêche l'utilisation du FinalTest comme jeu de validation de développement ou de sélection.
    /// </summary>
    public bool ValidationOnlyDevelopmentEvaluation { get; init; } = true;

    /// <summary>
    /// Metriques de regression (MAE, RMSE, R2) si applicable.
    /// </summary>
    public RegressionMetricsReport? RegressionMetrics { get; init; }

    /// <summary>
    /// Metriques de classification binaire (Accuracy, AUC, F1, Precision, Recall) si applicable.
    /// </summary>
    public BinaryMetricsReport? BinaryMetrics { get; init; }

    /// <summary>
    /// Metriques de detection d'anomalies si applicable.
    /// </summary>

    /// <summary>
    /// Importance des features calculee par PermutationFeatureImportance (PFI)
    /// apres l'entrainement (Regression et BinaryClassification uniquement).
    /// La PFI n'est pas applicable a la detection d'anomalies non-supervisee
    /// (RandomizedPCA) car ML.NET ne supporte pas PFI pour ce type de tache :
    /// la liste est vide pour le modele Anomaly.
    /// </summary>
    public List<FeatureImportanceEntry> TopFeatures { get; init; } = new();

    /// <summary>
    /// Rapport de qualité du dataset soumis à l'entrainement.
    /// </summary>
    public DatasetQualityReport? DatasetQuality { get; init; }

    /// <summary>
    /// Statistiques descriptives par feature calculees sur le dataset d'entrainement.
    /// Clef : nom de la feature. Valeur : statistiques (mean, mediane, std, percentiles).
    /// </summary>
    public Dictionary<string, FeatureStatisticsEntry>? FeatureStatistics { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Hyperparametres utilises pour l'entrainement.
    /// </summary>
    public Dictionary<string, object> Hyperparameters { get; init; } = new();

    /// <summary>
    /// Résultats de validation répétée et intervalles de confiance.
    /// </summary>
    public StatisticalEvaluationReport? StatisticalEvaluation { get; init; }
}

/// <summary>
/// Metriques de regression.
/// </summary>
public record RegressionMetricsReport
{
    public double MeanAbsoluteError { get; init; }
    public double RootMeanSquaredError { get; init; }
    public double RSquared { get; init; }
    public double? MedianAbsoluteError { get; init; }
    public double? P90AbsoluteError { get; init; }
    public double? P95AbsoluteError { get; init; }
    public double? MeanBias { get; init; }
}

/// <summary>
/// Metriques de classification binaire.
/// </summary>
public record BinaryMetricsReport
{
    public double Accuracy { get; init; }
    public double AreaUnderRocCurve { get; init; }
    /// <summary>
    /// Aire sous la courbe Precision-Recall (AUPRC). Plus informative pour datasets fortement deséquilibrés.
    /// </summary>
    public double? AreaUnderPrecisionRecallCurve { get; init; }
    public double F1Score { get; init; }
    public double PositivePrecision { get; init; }
    public double PositiveRecall { get; init; }
    /// <summary>
    /// Precision@K : precision observee pour les top-K predictions (clef = K en string). Utile pour priorisation.
    /// </summary>
    public Dictionary<string, double>? PrecisionAtK { get; init; }
    /// <summary>
    /// Brier Score persiste dans le rapport d'entrainement pour surveiller la calibration.
    /// Valeur plus faible indique une meilleure calibration.
    /// </summary>
    public double? BrierScore { get; init; }
    public double? SuggestedThreshold { get; init; }
    public string ThresholdCalibrationDataset { get; init; } = "NOT_AVAILABLE";
    public string ThresholdCalibrationProtocol { get; init; } = "NOT_AVAILABLE";
}

/// <summary>
/// Statistiques d'inference collectees au runtime.
/// </summary>
public record InferenceStats
{
    /// <summary>
    /// Nombre total de predictions effectuees.
    /// </summary>
    public long TotalPredictions { get; init; }

    /// <summary>
    /// Temps moyen d'une prediction en millisecondes.
    /// </summary>
    public double AverageInferenceMs { get; init; }

    /// <summary>
    /// Nombre de predictions servies depuis le cache.
    /// </summary>
    public long CacheHits { get; init; }

    /// <summary>
    /// Nombre de predictions calculees (hors cache).
    /// </summary>
    public long CacheMisses { get; init; }

    /// <summary>
    /// Date et heure de la derniere prediction effectuee.
    /// </summary>
    public DateTime? LastPredictionAt { get; init; }

    /// <summary>
    /// Taux de hit du cache (0.0 - 1.0).
    /// </summary>
    public double CacheHitRate => TotalPredictions > 0 ? (double)CacheHits / TotalPredictions : 0.0;
}

/// <summary>
/// Entree d'importance d'une feature calculee par PermutationFeatureImportance (PFI).
/// Contient le nom lisible de la feature (issu des SlotNames du schema ML.NET)
/// et son score d'importance (valeur absolue du delta de metrique apres permutation).
/// Un score plus eleve signifie une contribution plus importante au modele.
/// </summary>
public record FeatureImportanceEntry
{
    /// <summary>
    /// Nom lisible de la feature (ex: "AgentRating", "CategorieIdEncoded[3]").
    /// Jamais un indice numerique brut.
    /// </summary>
    public string FeatureName { get; init; } = string.Empty;

    /// <summary>
    /// Score d'importance absolue (delta R2 pour la regression,
    /// delta AUC pour la classification binaire).
    /// </summary>
    public double ImportanceScore { get; init; }
}