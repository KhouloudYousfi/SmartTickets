using Microsoft.ML;
using SmartTickets.ML.Configuration;

namespace SmartTickets.ML.Training.Pipelines;

/// <summary>
/// Contrat d'un pipeline d'entrainement ML.NET.
/// Definit la construction du IEstimator et les metadonnees associees.
/// Toutes les proprietes sont connues par le pipeline lui-meme,
/// rendant le TrainerService completement generique (zero switch sur nom, type ou fichier).
/// </summary>
public interface ITrainingPipeline
{
    /// <summary>
    /// Nom unique du modele (ex: "Resolution", "SlaRisk", "Anomaly", "Satisfaction").
    /// Doit correspondre au nom utilise par IModelProvider.
    /// </summary>
    string ModelName { get; }

    /// <summary>
    /// Type de tache ML : Regression, BinaryClassification, AnomalyDetection.
    /// Enum pour eviter les fautes de frappe sur les chaines.
    /// </summary>
    MlTaskType TaskType { get; }

    /// <summary>
    /// Nom de l'algorithme ML utilise (informationnel).
    /// Exemple : "FastTree Regression", "LightGBM", "Randomized PCA".
    /// </summary>
    string AlgorithmName { get; }

    /// <summary>
    /// Nom de la colonne Label dans le Data Model.
    /// Vide pour les taches non-supervisees (AnomalyDetection).
    /// </summary>
    string LabelColumnName { get; }

    /// <summary>
    /// Nom de la colonne Features concatenees.
    /// </summary>
    string FeatureColumnName { get; }

    /// <summary>
    /// Type du Data Model d'entree utilise par ce pipeline.
    /// Permet au Trainer generique de charger les donnees sans switch.
    /// </summary>
    Type InputType { get; }

    /// <summary>
    /// Nom du fichier .zip de sauvegarde du modele.
    /// Exemple : "resolution-time.zip".
    /// Le TrainerService utilise cette valeur directement, sans switch.
    /// </summary>
    string ModelFileName { get; }

    /// <summary>
    /// Nom de la propriété DateTime utilisée pour le split chronologique train/test.
    /// Null = split aléatoire (legacy).
    /// </summary>
    string? ChronologicalSortColumnName { get; }

    /// <summary>
    /// Construit le pipeline ML.NET complet (pretraitement + trainer).
    /// Le pipeline retourne est pret a etre entraine avec Fit().
    /// </summary>
    /// <param name="mlContext">Contexte ML.NET partage.</param>
    /// <returns>Pipeline IEstimator pret a l'entrainement.</returns>
    IEstimator<ITransformer> BuildPipeline(MLContext mlContext);
}
