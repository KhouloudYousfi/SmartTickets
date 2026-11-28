using Microsoft.ML;

namespace SmartTickets.ML.Training.Quality;

/// <summary>
/// Contrat d'un service de validation de la qualite d'un dataset avant entrainement.
/// Le service produit un rapport structuré avec warnings et blocages pour éviter
/// de lancer des entrainements sur des donnees incoherentes ou trop faibles.
/// </summary>
public interface IDatasetQualityService
{
    /// <summary>
    /// Analyse la qualite d'un dataset ML.NET avant l'entrainement.
    /// </summary>
    /// <param name="dataView">Dataset source a analyser.</param>
    /// <param name="modelName">Nom du modele cible.</param>
    /// <param name="inputType">Type du DTO d'entree utilise par ce pipeline.</param>
    /// <param name="labelColumnName">Nom de la colonne label (si applicable).</param>
    /// <param name="cancellationToken">Token d'annulation.</param>
    /// <returns>Rapport de qualite du dataset.</returns>
    Task<DatasetQualityReport> AnalyzeAsync(
        IDataView dataView,
        string modelName,
        Type inputType,
        string? labelColumnName = null,
        CancellationToken cancellationToken = default);
}
