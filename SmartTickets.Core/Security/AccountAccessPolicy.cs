using SmartTickets.Core.Entities;

namespace SmartTickets.Core.Security;

public static class AccountAccessPolicy
{
    public static bool CanAuthenticate(AppUser? user)
    {
        if (user is not { IsActive: true })
        {
            return false;
        }

        return true;
    }

    public static void EnsureCanAuthenticate(AppUser? user)
    {
        if (!CanAuthenticate(user))
        {
            throw new UnauthorizedAccessException("Email ou mot de passe incorrect.");
        }
    }
}
