namespace SmartTickets.ML.Ranking.Models;

/// <summary>
/// Vecteur des critères quantitatifs utilisés par le moteur TOPSIS.
/// Chaque instance représente un ticket sous la forme d'un ensemble
/// de valeurs numériques normalisables, indépendamment du domaine métier.
/// </summary>
public sealed class TopsisCriteriaVector
{
    /// <summary>
    /// Identifiant du ticket.
    /// </summary>
    public int TicketId { get; init; }

    /// <summary>
    /// Valeur numérique de la priorité existante du ticket.
    /// </summary>
    public double Priorite { get; init; }

    /// <summary>
    /// Ancienneté du ticket en heures.
    /// </summary>
    public double Anciennete { get; init; }

    /// <summary>
    /// Future breach probability, or 1.0 when the SLA is already overdue.
    /// </summary>
    public double RisqueSla { get; init; }
    public bool SlaAlreadyOverdue { get; init; }

    /// <summary>
    /// Nombre de collaborateurs distincts par AgentId; une liste absente vaut zéro.
    /// </summary>
    public double NombreCollaborateurs { get; init; }

    /// <summary>
    /// Satisfaction prédite (échelle 1.0 - 5.0).
    /// Critère de type Cost (à minimiser) : une faible satisfaction
    /// indique un client potentiellement insatisfait, ce qui augmente l'urgence.
    /// </summary>
    public double Satisfaction { get; init; }

    /// <summary>
    /// Durée estimée de l'intervention en minutes; une durée absente exclut le ticket avant la création du vecteur.
    /// </summary>
    public double DureeEstimee { get; init; }

    /// <summary>
    /// Retourne les valeurs des critères sous forme de tableau ordonné,
    /// dans le même ordre que les poids définis dans <see cref="TopsisWeights"/>.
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
}
