namespace SmartTickets.Core.Exceptions;

public sealed class MicrosoftAccountLinkConflictException : Exception
{
    public MicrosoftAccountLinkConflictException(string message)
        : base(message)
    {
    }
}
