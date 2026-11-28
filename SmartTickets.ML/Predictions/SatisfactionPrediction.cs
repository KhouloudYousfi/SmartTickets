using Microsoft.ML.Data;

namespace SmartTickets.ML.Predictions;

/// <summary>
/// Sortie du modele de prediction de satisfaction.
/// </summary>
public class SatisfactionPrediction
{
    /// <summary>
    /// Note de satisfaction predite (1.0 - 5.0).
    /// </summary>
    [ColumnName("Score")]
    public float NotePredite { get; set; }
}