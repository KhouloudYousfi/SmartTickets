namespace SmartTickets.ML.Ranking.Models;

/// <summary>
/// Résultat du classement TOPSIS pour un ticket.
/// Contient le rang, le coefficient de proximité et les valeurs
/// intermédiaires permettant de générer une explication.
/// </summary>
public sealed class TopsisResult
{
    /// <summary>
    /// Identifiant du ticket.
    /// </summary>
    public int TicketId { get; init; }

    /// <summary>
    /// Rang dans le classement (1 = plus prioritaire).
    /// </summary>
    public int Rank { get; init; }

    /// <summary>
    /// Coefficient de proximité avec la solution idéale (0.0 - 1.0).
    /// Plus la valeur est proche de 1.0, plus le ticket est prioritaire.
    /// </summary>
    public double ClosenessCoefficient { get; init; }

    /// <summary>
    /// Valeurs normalisées et pondérées (v_ij) pour chaque critère.
    /// L'ordre correspond à celui de <see cref="TopsisCriteriaVector.ToArray"/>.
    /// </summary>
    public double[] WeightedValues { get; init; } = Array.Empty<double>();

    public double[] NormalizedValues { get; init; } = Array.Empty<double>();
    public double[] IdealPositive { get; init; } = Array.Empty<double>();
    public double[] IdealNegative { get; init; } = Array.Empty<double>();
    /// <summary>
    /// Distance euclidienne à la solution idéale positive (A+).
    /// </summary>
    public double DistancePositive { get; init; }

    /// <summary>
    /// Distance euclidienne à la solution idéale négative (A−).
    /// </summary>
    public double DistanceNegative { get; init; }
}
