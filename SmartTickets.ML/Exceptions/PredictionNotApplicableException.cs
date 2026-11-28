namespace SmartTickets.ML.Exceptions;

/// <summary>
/// Exception levee lorsque la prediction ML n'est pas applicable pour un ticket
/// au regard de la regle de production activee.
/// </summary>
public sealed class PredictionNotApplicableException : Exception
{
    public PredictionNotApplicableException(string message)
        : base(message)
    {
    }
}