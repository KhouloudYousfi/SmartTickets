using SmartTickets.ML.Configuration;

namespace SmartTickets.ML.Training.Evaluation;

/// <summary>
/// Resultat d'une evaluation de modele ML.NET.
/// Contient les metriques specifiques selon le type de tache
/// (Regression, BinaryClassification, AnomalyDetection).
/// </summary>
public sealed record ModelEvaluationResult
{
    public string? TrainingRunId { get; init; }
    public string EvaluationSet { get; init; } = "Validation";
    /// <summary>
    /// Nom du modele evalue (ex: "Resolution", "SlaRisk", "Anomaly", "Satisfaction").
    /// </summary>
    public string ModelName { get; init; } = string.Empty;

    /// <summary>
    /// Type de tache ML : Regression, BinaryClassification, AnomalyDetection.
    /// Enum fortement type pour eviter les fautes de frappe.
    /// </summary>
    public MlTaskType TaskType { get; init; }

    /// <summary>
    /// Nombre d'exemples dans le dataset de test.
    /// </summary>
    public long TestSetSize { get; init; }

    // === Metriques Regression ===

    /// <summary>
    /// Root Mean Squared Error (erreur quadratique moyenne).
    /// Unite identique au label (minutes pour TempsResolution, points pour Satisfaction).
    /// Plus c'est faible, mieux c'est.
    /// </summary>
    public double? Rms { get; init; }

    /// <summary>
    /// Mean Absolute Error (erreur absolue moyenne).
    /// Plus interpretable que RMSE car lineaire.
    /// </summary>
    public double? Mae { get; init; }

    /// <summary>
    /// Coefficient de determination R^2.
    /// 1.0 = prediction parfaite. 0.0 = aussi bon que la moyenne. Negatif = pire.
    /// </summary>
    public double? Rsquared { get; init; }

    /// <summary>
    /// Loss function (fonction de perte) sur le dataset de test.
    /// </summary>
    public double? LossFunction { get; init; }
    public double? MedianAbsoluteError { get; init; }
    public double? P90AbsoluteError { get; init; }
    public double? P95AbsoluteError { get; init; }
    public double? MeanBias { get; init; }

    // === Metriques Binary Classification ===

    /// <summary>
    /// Aire sous la courbe ROC (Receiver Operating Characteristic).
    /// 1.0 = classification parfaite. 0.5 = aleatoire.
    /// </summary>
    public double? Auc { get; init; }

    /// <summary>
    /// Aire sous la courbe Precision-Recall.
    /// Plus sensible que AUC pour les datasets desequilibres.
    /// </summary>
    public double? AuPrc { get; init; }

    /// <summary>
    /// F1 Score : moyenne harmonique de Precision et Recall.
    /// 1.0 = parfait. Equilibre entre faux positifs et faux negatifs.
    /// </summary>
    public double? F1Score { get; init; }

    /// <summary>
    /// Accuracy (taux de predictions correctes).
    /// Peut etre trompeur sur les datasets desequilibres.
    /// </summary>
    public double? Accuracy { get; init; }

    /// <summary>
    /// Precision : proportion de vrais positifs parmi les positifs predits.
    /// </summary>
    public double? PositivePrecision { get; init; }

    /// <summary>
    /// Recall (Sensitivity) : proportion de vrais positifs detectes.
    /// </summary>
    public double? PositiveRecall { get; init; }

    /// <summary>
    /// Brier Score : moyenne des carres de l'erreur entre probabilite predite et label (0/1).
    /// Plus c'est faible, mieux c'est (0 = parfait).
    /// </summary>
    public double? BrierScore { get; init; }
    public Dictionary<string, double>? PrecisionAtK { get; init; }

    // === Metriques Anomaly Detection ===

    /// <summary>
    /// Score moyen de reconstruction sur le dataset de test.
    /// Utilise comme reference pour definir le seuil d'anomalie.
    /// </summary>
    public double? MeanReconstructionError { get; init; }

    /// <summary>
    /// Ecart-type du score de reconstruction.
    /// </summary>
    public double? StdReconstructionError { get; init; }

    /// <summary>
    /// Seuil suggere pour qualifier une anomalie (mean + 2*std).
    /// </summary>
    public double? SuggestedThreshold { get; init; }

    /// <summary>
    /// Horodatage UTC de l'evaluation.
    /// </summary>
    public DateTime EvaluatedAt { get; init; } = DateTime.UtcNow;

    /// <summary>
    /// Duree de l'entrainement en millisecondes.
    /// </summary>
    public long TrainingDurationMs { get; init; }
}
