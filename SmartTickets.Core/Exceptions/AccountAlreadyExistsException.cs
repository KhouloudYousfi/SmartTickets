namespace SmartTickets.Core.Exceptions;

public sealed class AccountAlreadyExistsException : Exception
{
    public AccountAlreadyExistsException()
        : base("Un compte existe déjà avec cette adresse e-mail.")
    {
    }
}
