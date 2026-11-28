using Microsoft.AspNetCore.Http;

namespace SmartTickets.Infrastructure.Services;

internal static class RefreshTokenCookieOptions
{
    public static CookieOptions Create(HttpRequest request, DateTime? expires = null)
    {
        var isSecure = request.IsHttps;
        return new CookieOptions
        {
            HttpOnly = true,
            Secure = isSecure,
            SameSite = isSecure ? SameSiteMode.None : SameSiteMode.Lax,
            Expires = expires,
            Path = "/api/auth"
        };
    }
}
