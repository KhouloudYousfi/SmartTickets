using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using SmartTickets.Core.DTOs.Auth;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Core.Interfaces;
using SmartTickets.Core.Security;
using SmartTickets.Infrastructure.Data;
using Microsoft.AspNetCore.Http;

namespace SmartTickets.Infrastructure.Services;

/// <summary>
/// Service d'authentification hybride supportant l'authentification locale (BCrypt)
/// et Microsoft Entra ID (OAuth 2.0 / OpenID Connect).
/// Gere la connexion, le refresh token, la liaison de compte Microsoft
/// et la deconnexion. Le provisionnement local est gere separement.
/// </summary>
public class AuthService : IAuthService
{
    private readonly AppDbContext _context;
    private readonly ITokenService _tokenService;
    private readonly IConfiguration _config;
    private readonly ITokenReplayCache? _tokenReplayCache;

    public AuthService(
        AppDbContext context,
        ITokenService tokenService,
        IConfiguration config,
        ITokenReplayCache? tokenReplayCache = null)
    {
        _context = context;
        _tokenService = tokenService;
        _config = config;
        _tokenReplayCache = tokenReplayCache;
    }

    private static string NormalizeEmail(string? email)
    {
        return (email ?? string.Empty).Trim().ToLowerInvariant();
    }

    public async Task<AuthResponse> LoginAsync(
        LoginRequest request,
        HttpResponse httpResponse,
        CancellationToken ct = default)
    {
        var normalizedEmail = NormalizeEmail(request.Email);
        var user = await _context.AppUsers
            .FirstOrDefaultAsync(u => u.Email.ToLower() == normalizedEmail, ct);

        if (user == null
            || user.AuthProvider != AuthProvider.Local
            || !LocalPasswordHasher.Verify(request.Password, user.MotDePasseHash))
        {
            throw new UnauthorizedAccessException("Email ou mot de passe incorrect.");
        }

        AccountAccessPolicy.EnsureCanAuthenticate(user);

        return await _tokenService.GenerateAuthResponseAsync(user, httpResponse, ct);
    }

    public async Task<AuthResponse> MicrosoftLoginAsync(
        MicrosoftLoginRequest request,
        HttpResponse httpResponse,
        CancellationToken ct = default)
    {
        EnsureMicrosoftLoginEnabled();
        var principal = await ValidateMicrosoftIdTokenAsync(request.IdToken, ct);

        var oid = principal.FindFirst("oid")?.Value
            ?? throw new UnauthorizedAccessException("Claim 'oid' manquant.");
        var email = principal.FindFirst("preferred_username")?.Value
            ?? principal.FindFirst("email")?.Value
            ?? throw new UnauthorizedAccessException("Email manquant dans le token.");
        email = NormalizeEmail(email);

        var restrictedDomain = _config["Auth:RestrictedDomain"];
        if (!string.IsNullOrEmpty(restrictedDomain))
        {
            var emailDomain = email.Split('@').LastOrDefault();
            if (emailDomain != restrictedDomain)
            {
                throw new UnauthorizedAccessException(
                    $"Seuls les emails @{restrictedDomain} sont autorisés.");
            }
        }

        var user = await FindProvisionedMicrosoftAccountAsync(oid, email, ct);

        return await _tokenService.GenerateAuthResponseAsync(user, httpResponse, ct);
    }

    internal async Task<AppUser> FindProvisionedMicrosoftAccountAsync(
        string objectId,
        string email,
        CancellationToken ct = default)
    {
        var user = await _context.AppUsers
            .FirstOrDefaultAsync(account => account.MicrosoftId == objectId, ct);

        if (!AccountAccessPolicy.CanAuthenticate(user)
            || !string.Equals(
                NormalizeEmail(user!.Email),
                NormalizeEmail(email),
                StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("Email ou mot de passe incorrect.");
        }

        return user!;
    }

    public async Task<AuthResponse> RefreshTokenAsync(
        HttpRequest httpRequest,
        HttpResponse httpResponse,
        CancellationToken ct = default)
    {
        var refreshToken = httpRequest.Cookies["refreshToken"];

        if (string.IsNullOrEmpty(refreshToken))
        {
            httpResponse.Cookies.Delete(
                "refreshToken",
                RefreshTokenCookieOptions.Create(httpRequest));
            throw new UnauthorizedAccessException("Refresh token manquant.");
        }

        try
        {
            return await _tokenService.RotateRefreshTokenAsync(
                refreshToken,
                httpResponse,
                ct);
        }
        catch (UnauthorizedAccessException)
        {
            httpResponse.Cookies.Delete(
                "refreshToken",
                RefreshTokenCookieOptions.Create(httpRequest));
            throw;
        }
    }

    public async Task LogoutAsync(
        HttpRequest httpRequest,
        HttpResponse httpResponse,
        CancellationToken ct = default)
    {
        var refreshToken = httpRequest.Cookies["refreshToken"];

        try
        {
            if (!string.IsNullOrEmpty(refreshToken))
            {
                await _tokenService.TryRevokeRefreshTokenAsync(refreshToken, ct: ct);
            }
        }
        finally
        {
            httpResponse.Cookies.Delete(
                "refreshToken",
                RefreshTokenCookieOptions.Create(httpRequest));
        }
    }

    public async Task<UserDto?> GetCurrentUserAsync(
        ClaimsPrincipal userPrincipal,
        CancellationToken ct = default)
    {
        var userIdClaim = userPrincipal.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        if (string.IsNullOrEmpty(userIdClaim) || !int.TryParse(userIdClaim, out var userId))
        {
            return null;
        }

        var user = await _context.AppUsers
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId, ct);

        if (user == null) return null;

        return new UserDto
        {
            Id = user.Id,
            Email = user.Email,
            Nom = user.Nom,
            Prenom = user.Prenom,
            AuthProvider = user.AuthProvider.ToString(),
            IsEmailVerified = user.IsEmailVerified,
        };
    }

    public async Task<AuthResponse> LinkMicrosoftAccountAsync(
        int userId,
        LinkMicrosoftRequest request,
        HttpResponse httpResponse,
        CancellationToken ct = default)
    {
        EnsureMicrosoftLoginEnabled();
        var user = await _context.AppUsers.FindAsync(new object[] { userId }, ct);

        if (!AccountAccessPolicy.CanAuthenticate(user)
            || user!.AuthProvider != AuthProvider.Local
            || string.IsNullOrWhiteSpace(user.MotDePasseHash))
        {
            throw new UnauthorizedAccessException("Email ou mot de passe incorrect.");
        }

        if (!LocalPasswordHasher.Verify(request.CurrentPassword, user.MotDePasseHash))
        {
            throw new UnauthorizedAccessException("Email ou mot de passe incorrect.");
        }

        var principal = await ValidateMicrosoftIdTokenAsync(request.IdToken, ct);

        var oid = principal.FindFirst("oid")?.Value
            ?? throw new UnauthorizedAccessException("Claim 'oid' manquant.");
        var tenantId = principal.FindFirst("tid")?.Value;
        var microsoftEmail = NormalizeEmail(
            principal.FindFirst("preferred_username")?.Value
            ?? principal.FindFirst("email")?.Value);

        if (!string.Equals(user.Email, microsoftEmail, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("Email ou mot de passe incorrect.");
        }

        var existingMicrosoft = await _context.AppUsers
            .FirstOrDefaultAsync(u => u.MicrosoftId == oid && u.Id != userId, ct);

        if (existingMicrosoft != null)
        {
            throw new InvalidOperationException("Ce compte Microsoft est déjà lié à un autre utilisateur.");
        }

        user.MicrosoftId = oid;
        user.MicrosoftTenantId = tenantId;
        user.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync(ct);
        await _tokenService.RevokeAllUserTokensAsync(userId, ct);

        return await _tokenService.GenerateAuthResponseAsync(user, httpResponse, ct);
    }

    /// <summary>
    /// Valide cryptographiquement un ID Token Microsoft via les cles JWKS d'Entra ID.
    /// </summary>
    private async Task<ClaimsPrincipal> ValidateMicrosoftIdTokenAsync(
        string idToken, CancellationToken ct)
    {
        EnsureMicrosoftLoginEnabled();
        var clientId = _config["AzureAd:ClientId"];
        var tenantId = _config["AzureAd:TenantId"];
        var tokenReplayCache = _tokenReplayCache
            ?? throw new InvalidOperationException("Microsoft Login requires an ID-token replay cache.");
        var configManager = new ConfigurationManager<OpenIdConnectConfiguration>(
            $"https://login.microsoftonline.com/{tenantId}/v2.0/.well-known/openid-configuration",
            new OpenIdConnectConfigurationRetriever());

        var openIdConfig = await configManager.GetConfigurationAsync(ct);

        var validationParameters = CreateMicrosoftTokenValidationParameters(
            clientId,
            tenantId,
            openIdConfig.SigningKeys,
            tokenReplayCache);

        var handler = new JwtSecurityTokenHandler();

        try
        {
            var principal = handler.ValidateToken(idToken, validationParameters, out _);
            return principal;
        }
        catch (SecurityTokenException ex)
        {
            throw new UnauthorizedAccessException(
                "Token Microsoft invalide.", ex);
        }
    }

    private void EnsureMicrosoftLoginEnabled()
    {
        if (!bool.TryParse(_config["AzureAd:Enabled"], out var enabled) || !enabled)
        {
            throw new NotSupportedException("Microsoft Login is disabled.");
        }

        if (!Guid.TryParse(_config["AzureAd:TenantId"], out var tenantId)
            || tenantId == Guid.Empty
            || !Guid.TryParse(_config["AzureAd:ClientId"], out var clientId)
            || clientId == Guid.Empty)
        {
            throw new InvalidOperationException(
                "Microsoft Login is enabled but its tenant or client configuration is invalid.");
        }
    }

    internal static TokenValidationParameters CreateMicrosoftTokenValidationParameters(
        string? clientId,
        string? configuredTenantId,
        IEnumerable<SecurityKey> signingKeys,
        ITokenReplayCache tokenReplayCache)
    {
        ArgumentNullException.ThrowIfNull(signingKeys);
        ArgumentNullException.ThrowIfNull(tokenReplayCache);

        return new TokenValidationParameters
        {
            ValidateIssuer = true,
            IssuerValidator = (issuer, token, _) =>
                ValidateMicrosoftIssuer(issuer, token, configuredTenantId),
            ValidateAudience = true,
            ValidAudience = clientId,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(5),
            RequireSignedTokens = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys = signingKeys,
            ValidateTokenReplay = true,
            TokenReplayCache = tokenReplayCache
        };
    }

    internal static string ValidateMicrosoftIssuer(
        string issuer,
        SecurityToken securityToken,
        string? configuredTenantId)
    {
        if (securityToken is not JwtSecurityToken jwtToken)
            throw new SecurityTokenInvalidIssuerException("Microsoft ID token issuer cannot be validated.");

        var tokenTenantId = jwtToken.Claims.FirstOrDefault(claim => claim.Type == "tid")?.Value;
        if (!Guid.TryParse(tokenTenantId, out var parsedTenantId))
            throw new SecurityTokenInvalidIssuerException("Microsoft ID token has no valid tenant ID.");

        var expectedIssuer = $"https://login.microsoftonline.com/{parsedTenantId:D}/v2.0";
        if (!string.Equals(issuer, expectedIssuer, StringComparison.OrdinalIgnoreCase))
            throw new SecurityTokenInvalidIssuerException("Microsoft ID token issuer does not match its tenant ID.");

        var configuredTenant = configuredTenantId?.Trim();
        if (!string.IsNullOrEmpty(configuredTenant) &&
            !string.Equals(configuredTenant, "common", StringComparison.OrdinalIgnoreCase) &&
            Guid.TryParse(configuredTenant, out var expectedTenantId) &&
            expectedTenantId != parsedTenantId)
        {
            throw new SecurityTokenInvalidIssuerException("Microsoft ID token tenant does not match the configured tenant.");
        }

        return issuer;
    }
}