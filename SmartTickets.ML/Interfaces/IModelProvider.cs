using Microsoft.ML;
using SmartTickets.ML.Configuration;

namespace SmartTickets.ML.Interfaces;

/// <summary>
/// Contrat du fournisseur de modeles ML.
/// </summary>
public interface IModelProvider
{
    /// <summary>
    /// Obtient le modele charge pour un nom donne.
    /// </summary>
    /// <param name="modelName">Nom du modele.</param>
    /// <returns>Modele pret a l'emploi.</returns>
    Task<ITransformer> GetModelAsync(string modelName);

    /// <summary>
    /// Force le rechargement d'un modele.
    /// </summary>
    /// <param name="modelName">Nom du modele a recharger.</param>
    Task ReloadModelAsync(string modelName);

    /// <summary>
    /// Verifie si un modele est disponible.
    /// </summary>
    /// <param name="modelName">Nom du modele.</param>
    /// <returns>True si le modele est disponible.</returns>
    bool IsModelAvailable(string modelName);

    /// <summary>
    /// Obtient les metadonnees d'un modele charge.
    /// Retourne null si le modele n'a jamais ete charge ou si les metadonnees sont absentes.
    /// </summary>
    /// <param name="modelName">Nom du modele.</param>
    /// <returns>Metadonnees du modele, ou null si indisponibles.</returns>
    ModelMetadata? GetMetadata(string modelName);

    /// <summary>
    /// Enregistre les statistiques d'une inference (prediction) pour un modele.
    /// </summary>
    /// <param name="modelName">Nom du modele.</param>
    /// <param name="fromCache">Indique si la prediction a ete servie depuis le cache.</param>
    /// <param name="durationMs">Duree de calcul de l'inference en millisecondes.</param>
    void RecordInference(string modelName, bool fromCache, double durationMs);
}