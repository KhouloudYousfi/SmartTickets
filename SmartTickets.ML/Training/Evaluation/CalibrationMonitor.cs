using Microsoft.Extensions.Logging;
using SmartTickets.ML.Configuration;

namespace SmartTickets.ML.Training.Evaluation;

/// <summary>
/// Interface pour la surveillance de la calibration (Brier Score) entre versions de modele.
/// Permet d'alerter (via logger) ou de declencher des actions complementaires si la calibration se degrade.
/// </summary>
public interface ICalibrationMonitor
{
    /// <summary>
    /// Compare la calibration entre la metadata precedente (champion) et la metadata courante.
    /// </summary>
    /// <param name="previous">Metadata de la version precedente (peut etre null pour premiere sauvegarde).</param>
    /// <param name="current">Metadata de la version courante (doit etre non null).</param>
    void EvaluateCalibration(ModelMetadata? previous, ModelMetadata current);
}

/// <summary>
/// Implementation simple du moniteur de calibration : logge un avertissement si le Brier Score
/// s'aggrave au-dela d'un petit seuil entre deux versions consecutives.
/// <para/>
/// Comportement volontairement minimal : centralise l'alerte et laisse la decision
/// de recalibrage/reentrainement a un processus humain ou a une tache distincte.
/// </summary>
public class CalibrationMonitor : ICalibrationMonitor
{
    private readonly ILogger<CalibrationMonitor> _logger;

    // Seuil minimal de degradation acceptable. Valeur conservatrice (0.005 = 0.5 percentage point).
    private const double DefaultDegradationThreshold = 0.005;

    public CalibrationMonitor(ILogger<CalibrationMonitor> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public void EvaluateCalibration(ModelMetadata? previous, ModelMetadata current)
    {
        try
        {
            if (current?.Report?.BinaryMetrics == null)
            {
                // Rien a faire si la nouvelle version n'est pas une classification binaire
                return;
            }

            var currentBrier = current.Report.BinaryMetrics.BrierScore;

            if (previous?.Report?.BinaryMetrics == null)
            {
                _logger.LogInformation("CalibrationMonitor: premiere version publiee pour {ModelName}, Brier={Brier:F6}", current.Name, currentBrier ?? double.NaN);
                return;
            }

            var previousBrier = previous.Report.BinaryMetrics.BrierScore;

            // Si aucune valeur valide (null), ne rien faire
            if (!previousBrier.HasValue || !currentBrier.HasValue)
            {
                return;
            }

            var delta = currentBrier.Value - previousBrier.Value;

            if (delta > DefaultDegradationThreshold)
            {
                _logger.LogWarning(
                    "Calibration monitor: Brier score degrade pour {ModelName} : prev={Prev:F6}, curr={Curr:F6}, delta={Delta:F6}. Envisager une recalibration ou une revue des donnees.",
                    current.Name,
                    previousBrier ?? double.NaN,
                    currentBrier ?? double.NaN,
                    delta);
            }
            else
            {
                _logger.LogInformation("CalibrationMonitor: Brier stable pour {ModelName} : prev={Prev:F6}, curr={Curr:F6}", current.Name, previousBrier ?? double.NaN, currentBrier ?? double.NaN);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "CalibrationMonitor: exception lors de l'evaluation pour {ModelName}", current?.Name);
        }
    }
}
