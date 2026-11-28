namespace SmartTickets.ML.Exceptions;

/// <summary>
/// Exception levee lorsqu'un modele ML n'est pas trouve sur le disque.
/// </summary>
public class MlModelNotFoundException : Exception
{
    /// <summary>
    /// Nom du modele non trouve.
    /// </summary>
    public string ModelName { get; } = string.Empty;

    /// <summary>
    /// Chemin attendu du modele.
    /// </summary>
    public string ExpectedPath { get; } = string.Empty;

    public MlModelNotFoundException() : base("Modèle ML non trouvé.") { }

    public MlModelNotFoundException(string message) : base(message) { }

    public MlModelNotFoundException(string message, Exception inner) : base(message, inner) { }

    public MlModelNotFoundException(string modelName, string expectedPath)
        : base($"Modele ML '{modelName}' non trouve au chemin : {expectedPath}")
    {
        ModelName = modelName;
        ExpectedPath = expectedPath;
    }
}