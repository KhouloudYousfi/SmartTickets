using Microsoft.EntityFrameworkCore;
using SmartTickets.Core.Security;
using SmartTickets.Infrastructure.Data;

namespace SmartTickets.Api.Configuration;

public static class AccountAccessTokenValidation
{
    public static async Task<bool> IsAccountEligibleAsync(
        AppDbContext dbContext,
        int userId,
        CancellationToken cancellationToken)
    {
        var user = await dbContext.AppUsers
            .AsNoTracking()
            .SingleOrDefaultAsync(account => account.Id == userId, cancellationToken);

        return AccountAccessPolicy.CanAuthenticate(user);
    }
}
