namespace SmartTickets.Core.Enums;

// Détermine comment l'utilisateur s'est authentifié.
// Local = email/mot de passe BCrypt, Microsoft = OAuth via Entra ID.
public enum AuthProvider
{
    Local = 0,
    Microsoft = 1
}