namespace SmartTickets.ML.Configuration;

/// <summary>
/// Types de taches ML.NET supportees par SmartTickets.ML.
/// Utilise comme enum pour eviter les fautes de frappe sur les chaines.
/// </summary>
public enum MlTaskType
{
    /// <summary>
    /// Regression (prediction d'une valeur continue).
    /// Exemples : temps de resolution, note de satisfaction.
    /// </summary>
    Regression,

    /// <summary>
    /// Classification binaire (prediction vrai/faux).
    /// Exemple : risque de depassement SLA.
    /// </summary>
    BinaryClassification,

}
