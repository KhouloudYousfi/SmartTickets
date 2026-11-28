namespace SmartTickets.ML.Exceptions;

/// <summary>
/// Exception levee lors d'une erreur d'entrainement ML.
/// </summary>
public class MlTrainingException : Exception
{
    /// <summary>
    /// Nom du modele en cours d'entrainement.
    /// </summary>
    public string ModelName { get; } = string.Empty;

    /// <summary>
    /// Nombre d'echantillons utilises.
    /// </summary>
    public int? SampleCount { get; }

    public MlTrainingException() : base("Erreur d'entraînement ML.") { }

    public MlTrainingException(string message) : base(message) { }

    public MlTrainingException(string message, Exception innerException) : base(message, innerException) { }

    public MlTrainingException(string modelName, string message, int? sampleCount = null, Exception? inner = null)
        : base($"Erreur d'entrainement du modele '{modelName}' : {message}", inner)
    {
        ModelName = modelName;
        SampleCount = sampleCount;
    }
}