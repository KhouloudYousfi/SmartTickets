namespace SmartTickets.ML.Training.Quality;

/// <summary>
/// Statistiques descriptives d'une feature numérique calculées sur un jeu de données.
/// Contient moyenne, médiane, écart-type, min/max et percentiles clefs.
/// </summary>
public record FeatureStatisticsEntry
{
    public long Count { get; init; }
    public double Mean { get; init; }
    public double Median { get; init; }
    public double Std { get; init; }
    public double Min { get; init; }
    public double Max { get; init; }
    public double P5 { get; init; }
    public double P25 { get; init; }
    public double P50 { get; init; }
    public double P75 { get; init; }
    public double P95 { get; init; }
}