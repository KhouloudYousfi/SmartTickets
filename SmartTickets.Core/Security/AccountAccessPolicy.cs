using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;

namespace SmartTickets.Core.Security;

public static class AccountAccessPolicy
{
    public static bool CanAuthenticate(AppUser? user)
    {
        if (user is not { IsActive: true })
        {
            return false;
        }

        var isMicrosoftAccount =
            user.AuthProvider == AuthProvider.Microsoft
            || !string.IsNullOrWhiteSpace(user.MicrosoftId);

        return isMicrosoftAccount || user.IsEmailVerified;
    }

    public static void EnsureCanAuthenticate(AppUser? user)
    {
        if (!CanAuthenticate(user))
        {
            throw new UnauthorizedAccessException("Email ou mot de passe incorrect.");
        }
    }
}
