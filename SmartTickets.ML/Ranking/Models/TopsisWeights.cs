using System.ComponentModel.DataAnnotations;

namespace SmartTickets.ML.Ranking.Models;

/// <summary>
/// Poids configurables des critères TOPSIS.
/// Ces poids constituent les paramètres de la méthode MCDM
/// et sont externalisés dans la configuration afin de permettre
/// leur ajustement selon les besoins de l'organisation ou une
/// validation par des experts métier.
/// </summary>
public class TopsisWeights
{
    /// <summary>
    /// Nom de la section dans appsettings.json.
    /// </summary>
    public const string SectionName = "TopsisWeights";

    /// <summary>
    /// Poids de la priorité existante du ticket (critère benefit).
    /// </summary>
    [Range(0, 1)]
    public double Priorite { get; set; } = 0.20;

    /// <summary>
    /// Poids de l'ancienneté du ticket en heures (critère benefit).
    /// </summary>
    [Range(0, 1)]
    public double Anciennete { get; set; } = 0.15;

    /// <summary>
    /// Poids du risque de dépassement SLA (critère benefit — un risque élevé augmente l'urgence).
    /// </summary>
    [Range(0, 1)]
    public double RisqueSla { get; set; } = 0.35;

    // ScoreAnomalie and NombreMessages were removed in Phase 6B and are intentionally
    // not part of the runtime TOPSIS criterion set.

    /// <summary>
    /// Poids du nombre de collaborateurs sur le ticket (critère cost).
    /// </summary>
    [Range(0, 1)]
    public double NombreCollaborateurs { get; set; } = 0.05;

    /// <summary>
    /// Poids de la satisfaction prédite (critère cost — à minimiser).
    /// Une satisfaction faible indique un client potentiellement insatisfait,
    /// ce qui augmente l'urgence du ticket.
    /// </summary>
    [Range(0, 1)]
    public double Satisfaction { get; set; } = 0.20;

    /// <summary>
    /// Poids de la durée estimée (critère cost).
    /// </summary>
    [Range(0, 1)]
    public double DureeEstimee { get; set; } = 0.05;

    /// <summary>
    /// Vérifie que chaque poids est fini et compris entre 0 et 1, et que
    /// leur somme vaut 1.0 à la précision des flottants près.
    /// </summary>
    public bool IsValid
    {
        get
        {
            var values = ToArray();
            return values.All(value => double.IsFinite(value) && value >= 0.0 && value <= 1.0)
                && Math.Abs(values.Sum() - 1.0) <= 1e-9;
        }
    }

    /// <summary>
    /// Retourne les poids sous forme de tableau ordonné selon l'ordre des critères
    /// défini dans <see cref="TopsisCriteriaVector"/>.
    /// </summary>
    public double[] ToArray() => new[]
        {
            Priorite,
            Anciennete,
            RisqueSla,
            Satisfaction,
            DureeEstimee,
            NombreCollaborateurs
        };

    /// <summary>
    /// Retourne les types de critères dans le même ordre que <see cref="ToArray"/>.
    /// </summary>
    public static CriterionType[] GetCriterionTypes() => new[]
        {
            CriterionType.Benefit,  // Priorite
            CriterionType.Benefit,  // Anciennete
            CriterionType.Benefit,  // RisqueSla — risque élevé = urgence accrue
            CriterionType.Cost,     // Satisfaction
            CriterionType.Cost,     // DureeEstimee
            CriterionType.Cost      // NombreCollaborateurs
        };
}
