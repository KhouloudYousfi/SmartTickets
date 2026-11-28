using SmartTickets.ML.Ranking.Models;

namespace SmartTickets.ML.Ranking.Engine;

/// <summary>
/// Contrat générique d'un moteur de classement multicritère (MCDM).
/// L'implémentation ne manipule que des données numériques et est
/// totalement indépendante du domaine métier.
/// </summary>
public interface IRankingEngine
{
    /// <summary>
    /// Exécute le classement multicritère sur une collection de vecteurs de critères.
    /// </summary>
    /// <param name="criteriaVectors">Vecteurs de critères des tickets à classer.</param>
    /// <param name="weights">Poids associés à chaque critère.</param>
    /// <returns>Résultats du classement ordonnés par priorité décroissante.</returns>
    IReadOnlyList<TopsisResult> Rank(
        IReadOnlyList<TopsisCriteriaVector> criteriaVectors,
        TopsisWeights weights);
}
