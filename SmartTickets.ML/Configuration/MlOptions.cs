using System.ComponentModel.DataAnnotations;

namespace SmartTickets.ML.Configuration;

/// <summary>
/// Options configurables pour la couche Machine Learning de SmartTickets.
/// Injectees via IOptions&lt;MlOptions&gt; depuis appsettings.json (section "MachineLearning").
/// </summary>
public class MlOptions
{
    public const string SectionName = "MachineLearning";

    /// <summary>
    /// Chemin de base ou sont stockes les modeles entraines (.zip).
    /// Relatif au repertoire de l'application.
    /// </summary>
    [Required]
    public string ModelsBasePath { get; set; } = "Models";

    /// <summary>
    /// Chemin des logs d'entrainement.
    /// </summary>
    [Required]
    public string LogsPath { get; set; } = "Logs";

    /// <summary>
    /// Chemin des rapports JSON generes apres entrainement.
    /// </summary>
    [Required]
    public string ReportsPath { get; set; } = "artifacts/training/reports";

    /// <summary>
    /// Active l'entrainement automatique au demarrage de l'application.
    /// </summary>
    public bool EnableAutoTraining { get; set; } = false;

    /// <summary>
    /// Autorise les endpoints d'entrainement manuel hors Development.
    /// </summary>
    public bool AllowTrainingOutsideDevelopment { get; set; } = false;

    /// <summary>
    /// Intervalle entre deux entrainements automatiques.
    /// Defaut : 24 heures.
    /// </summary>
    public TimeSpan RetrainingInterval { get; set; } = TimeSpan.FromHours(24);

    /// <summary>
    /// Si true, effectue un entrainement immediat au demarrage de l'application,
    /// puis attend l'intervalle avant le cycle suivant.
    /// Si false, attend l'intervalle complet avant le premier entrainement.
    /// Defaut : true (entrainement immediat au demarrage).
    /// </summary>
    public bool TrainImmediatelyOnStartup { get; set; } = false;

    /// <summary>
    /// Active l'endpoint de health check ML.
    /// </summary>
    public bool EnableHealthCheck { get; set; } = true;

    /// <summary>
    /// Age maximale d'un modèle avant signalement d'obsolescence.
    /// </summary>
    [Range(1, 3650)]
    public int HealthCheckMaxModelAgeDays { get; set; } = 30;

    /// <summary>
    /// Nombre minimum d'echantillons requis pour l'entrainement d'un modele.
    /// </summary>
    [Range(10, 1000)]
    public int MinTrainingSamples { get; set; } = 100;

    /// <summary>
    /// Fraction utilisee pour la validation development (0.0 - 1.0).
    /// Le protocole supervisé courant est 80% train / 10% validation / 10% final test.
    /// </summary>
    [Range(0.0, 0.5)]
    public double ValidationFraction { get; set; } = 0.10;

    /// <summary>
    /// Fraction reservee au holdout final non consommé pendant le cycle de développement.
    /// </summary>
    [Range(0.0, 0.5)]
    public double FinalTestFraction { get; set; } = 0.10;

    /// <summary>
    /// Compatibilité legacy: conservé comme alias de la validation lors de l'appel d'API historiques.
    /// </summary>
    [Range(0.0, 0.5)]
    public double TestFraction { get; set; } = 0.10;

    /// <summary>
    /// Graine aleatoire pour la reproductibilite des entrainements.
    /// </summary>
    public int RandomSeed { get; set; } = 42;

    /// <summary>
    /// Nombre minimum d'exemples positifs requis pour entrainer un modele binaire.
    /// Si la valeur n'est pas atteinte, DatasetQualityService signalera un blocage.
    /// </summary>
    [Range(0, 10000)]
    public int MinimumPositiveCount { get; set; } = 30;

    /// <summary>
    /// Amelioration minimale requise pour qu'un challenger remplace le modele champion.
    /// Utilisee pour les metriques de regression/anomalie et comme seuil de reference
    /// pour les gains d'AUC en classification binaire.
    /// </summary>
    [Range(0.0, 1.0)]
    public double MinimumImprovementThreshold { get; set; } = 0.01;

    /// <summary>
    /// Seuil d'amelioration minimal requis sur le F1 score pour promouvoir un challenger
    /// en classification binaire.
    /// </summary>
    [Range(0.0, 1.0)]
    public double MinimumClassificationF1Threshold { get; set; } = 0.01;

    /// <summary>
    /// Seuil d'amelioration minimal requis sur le recall positif pour promouvoir un challenger
    /// en classification binaire.
    /// </summary>
    [Range(0.0, 1.0)]
    public double MinimumClassificationRecallThreshold { get; set; } = 0.01;

    /// <summary>
    /// Plancher absolu minimal pour R² sur les modeles de regression. Un modele qui n'atteint pas
    /// ce seuil ne sera jamais sauvegarde, meme s'il n'existe pas de champion.
    /// </summary>
    [Range(-1.0, 1.0)]
    public double MinimumAcceptableRSquared { get; set; } = 0.0; // valeur initiale prudente, a ajuster

    /// <summary>
    /// Exige une calibration calculable (Brier Score) avant toute promotion binaire.
    /// </summary>
    public bool RequireClassificationCalibration { get; set; } = true;

    /// <summary>
    /// Nombre de répétitions de validation statistique. Le protocole courant est une seule validation
    /// de modèle unique; une valeur > 1 ne représente qu'une analyse historique de stabilité.
    /// </summary>
    [Range(0, 20)]
    public int StatisticalEvaluationRepetitions { get; set; } = 1;

    /// <summary>
    /// Dispersion relative maximale tolérée entre répétitions.
    /// </summary>
    [Range(0.01, 1.0)]
    public double MaximumEvaluationRelativeStandardDeviation { get; set; } = 0.10;



    /// <summary>
    /// Configuration du modele de prediction du risque SLA.
    /// </summary>
    public ModelConfig SlaRisk { get; set; } = new()
    {
        ModelFileName = "model.zip",
        Algorithm = "FastForestBinaryClassification",
        Hyperparameters = new Dictionary<string, object>
        {
            ["numberOfLeaves"] = 32,
            ["numberOfTrees"] = 100,
            ["minimumExampleCountPerLeaf"] = 20,
            ["featureFraction"] = 0.7,
            ["seed"] = 42
        }
    };


    /// <summary>
    /// Configuration du modele de prediction de satisfaction.
    /// </summary>
    public ModelConfig Satisfaction { get; set; } = new()
    {
        ModelFileName = "model.zip",
        Algorithm = "FastForestRegression",
        Hyperparameters = new Dictionary<string, object>
        {
            ["numberOfTrees"] = 500,
            ["numberOfLeaves"] = 32,
            ["minimumExampleCountPerLeaf"] = 55,
            ["sampleWeight"] = "OFF",
            ["seed"] = 42
        }
    };
}

/// <summary>
/// Configuration individuelle d'un modele ML.
/// </summary>
public class ModelConfig
{
    /// <summary>
    /// Nom du fichier .zip du modele.
    /// </summary>
    [Required]
    public string ModelFileName { get; set; } = string.Empty;

    /// <summary>
    /// Nom de l'algorithme utilise (informationnel).
    /// </summary>
    public string Algorithm { get; set; } = string.Empty;

    /// <summary>
    /// Activer l'entrainement automatique au demarrage pour ce modele.
    /// </summary>
    public bool AutoTrain { get; set; } = false;

    /// <summary>
    /// Hyperparametres specifiques au modele (serialises en JSON).
    /// </summary>
    public Dictionary<string, object> Hyperparameters { get; set; } = new();

    /// <summary>
    /// Options fortement typées pour les algorithmes qui exposent des paramètres spécifiques.
    /// </summary>

    /// <summary>
    /// Options de prétraitement spécifiques à ce modèle (log/winsorize, etc.).
    /// Ces options sont désactivées par défaut pour éviter tout changement de comportement inattendu.
    /// </summary>
    public PreprocessingOptions Preprocessing { get; set; } = new();
}

/// <summary>
/// Options de prétraitement (activables manuellement via appsettings).
/// Ne sont pas activées par défaut — à activer uniquement après validation SME.
/// </summary>
public class PreprocessingOptions
{
    /// <summary>
    /// Appliquer une transformation log(1+x) sur certaines features numériques avant normalisation.
    /// </summary>
    public bool ApplyLogTransform { get; set; } = false;

    /// <summary>
    /// Activer le winsorizing/clipping sur les pourcentiles extrêmes (symétrique).
    /// Valeur entre 0.0 et 0.5 représentant la queue (ex: 0.05 => clip aux P5/P95).
    /// </summary>
    public double WinsorizeTailFraction { get; set; } = 0.0;
}