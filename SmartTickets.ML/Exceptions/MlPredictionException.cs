namespace SmartTickets.ML.Exceptions;

/// <summary>
/// Exception levee lors d'une erreur de prediction ML.
/// </summary>
public class MlPredictionException : Exception
{
    /// <summary>
    /// Nom du modele utilise pour la prediction.
    /// </summary>
    public string ModelName { get; } = string.Empty;

    /// <summary>
    /// Identifiant du ticket concerne.
    /// </summary>
    public int? TicketId { get; }

    public MlPredictionException() : base("Erreur de prédiction ML.") { }

    public MlPredictionException(string message) : base(message) { }

    public MlPredictionException(string message, Exception innerException) : base(message, innerException) { }

    public MlPredictionException(string modelName, string message, int? ticketId = null, Exception? inner = null)
        : base($"Erreur de prediction avec le modele '{modelName}' : {message}", inner)
    {
        ModelName = modelName;
        TicketId = ticketId;
    }
}