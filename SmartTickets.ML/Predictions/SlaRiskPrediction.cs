using Microsoft.ML.Data;

namespace SmartTickets.ML.Predictions;

/// <summary>
/// Sortie du modele de prediction du risque SLA.
/// </summary>
public class SlaRiskPrediction
{
    /// <summary>
    /// Probabilite de depassement SLA (0.0 - 1.0).
    /// </summary>
    [ColumnName("Probability")]
    public float ProbabiliteDepassement { get; set; }

    /// <summary>
    /// Prediction binaire : true = SLA depasse.
    /// </summary>
    [ColumnName("PredictedLabel")]
    public bool SlaDepasse { get; set; }

    /// <summary>
    /// Score brut du modele (avant calibration).
    /// </summary>
    [ColumnName("Score")]
    public float Score { get; set; }
}