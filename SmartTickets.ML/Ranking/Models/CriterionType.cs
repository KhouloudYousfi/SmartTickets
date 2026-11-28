namespace SmartTickets.ML.Ranking.Models;

/// <summary>
/// Type d'un critère dans la méthode TOPSIS.
/// </summary>
public enum CriterionType
{
    /// <summary>
    /// Critère à maximiser (benefit).
    /// </summary>
    Benefit,

    /// <summary>
    /// Critère à minimiser (cost).
    /// </summary>
    Cost
}
