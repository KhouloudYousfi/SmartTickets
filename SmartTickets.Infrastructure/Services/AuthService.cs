using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using SmartTickets.Core.DTOs.Auth;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Core.Exceptions;
using SmartTickets.Core.Interfaces;
using SmartTickets.Core.Security;
using SmartTickets.Infrastructure.Data;
using Microsoft.AspNetCore.Http;

namespace SmartTickets.Infrastructure.Services;

/// <summary>
/// Service d'authentification hybride supportant l'authentification locale (BCrypt)
/// et Microsoft Entra ID (OAuth 2.0 / OpenID Connect).
/// Gere l'inscription, la connexion locale et Microsoft, la liaison de compte et la deconnexion.
/// </summary>
public class AuthService : IAuthService
{
    private readonly AppDbContext _context;
    private readonly ITokenService _tokenService;
    private readonly IConfiguration _config;
    private readonly ITokenReplayCache? _tokenReplayCache;
    private readonly Func<string, CancellationToken, Task<ClaimsPrincipal>> _microsoftIdTokenValidator;

    public AuthService(
        AppDbContext context,
        ITokenService tokenService,
        IConfiguration config,
        ITokenReplayCache? tokenReplayCache = null)
        : this(context, tokenService, config, tokenReplayCache, null)
    {
    }

    internal AuthService(
        AppDbContext context,
        ITokenService tokenService,
        IConfiguration config,
        ITokenReplayCache? tokenReplayCache,
        Func<string, CancellationToken, Task<ClaimsPrincipal>>? microsoftIdTokenValidator)
    {
        _context = context;
        _tokenService = tokenService;
        _config = config;
        _tokenReplayCache = tokenReplayCache;
        _microsoftIdTokenValidator = microsoftIdTokenValidator ?? ValidateMicrosoftIdTokenAsync;
    }

    private static string NormalizeEmail(string? email)
    {
        return (email ?? string.Empty).Trim().ToLowerInvariant();
    }

    public async Task<AuthResponse> RegisterAsync(
        RegisterRequest request,
        HttpResponse httpResponse,
        CancellationToken ct = default)
    {
        var email = NormalizeEmail(request.Email);
        if (!new EmailAddressAttribute().IsValid(email) || email.Length > 200)
        {
            throw new ArgumentException("Veuillez saisir une adresse e-mail valide.");
        }

        if (string.IsNullOrWhiteSpace(request.Nom)
            || request.Nom.Trim().Length > 200
            || string.IsNullOrWhiteSpace(request.Prenom)
            || request.Prenom.Trim().Length > 200)
        {
            throw new ArgumentException("Le nom et le prénom sont obligatoires.");
        }

        if (!request.TermsAccepted)
        {
            throw new ArgumentException("Vous devez accepter les conditions d'utilisation.");
        }

        if (!LocalPasswordHasher.IsValidForBcrypt(request.Password))
        {
            throw new ArgumentException(
                "Le mot de passe doit contenir au moins 8 caractères et ne pas dépasser la limite autorisée.");
        }

        var passwordHash = LocalPasswordHasher.Hash(request.Password, _config);
        if (await _context.AppUsers.AnyAsync(
                user => user.Email.ToLower() == email,
                ct))
        {
            throw new AccountAlreadyExistsException();
        }

        var refreshToken = _tokenService.GenerateRefreshToken();
        var refreshTokenHash = _tokenService.HashRefreshTokenForStorage(refreshToken);
        PreparedAuthSession? preparedSession = null;
        var executionStrategy = _context.Database.CreateExecutionStrategy();

        try
        {
            await executionStrategy.ExecuteAsync(async () =>
            {
                _context.ChangeTracker.Clear();
                var existingUser = await _context.AppUsers
                    .AsNoTracking()
                    .FirstOrDefaultAsync(user => user.Email.ToLower() == email, ct);

                if (existingUser != null)
                {
                    // This token hash identifies a registration that committed before a retry.
                    var existingSession = await _context.RefreshTokens
                        .AsNoTracking()
                        .FirstOrDefaultAsync(token =>
                            token.UserId == existingUser.Id
                            && token.TokenHash == refreshTokenHash
                            && token.RevokedAt == null
                            && token.ExpiresAt > DateTime.UtcNow,
                            ct);

                    if (existingSession != null
                        && existingUser.AuthProvider == AuthProvider.Local
                        && existingUser.IsActive
                        && existingUser.MicrosoftId == null)
                    {
                        preparedSession = _tokenService.PrepareExistingAuthSession(
                            existingUser,
                            refreshToken,
                            existingSession.ExpiresAt,
                            httpResponse);
                        return;
                    }

                    throw new AccountAlreadyExistsException();
                }

                try
                {
                    await using var transaction = _context.Database.IsRelational()
                        ? await _context.Database.BeginTransactionAsync(ct)
                        : null;

                    var user = new AppUser
                    {
                        Email = email,
                        Nom = request.Nom.Trim(),
                        Prenom = request.Prenom.Trim(),
                        MotDePasseHash = passwordHash,
                        AuthProvider = AuthProvider.Local,
                        MicrosoftId = null,
                        MicrosoftTenantId = null,
                        IsActive = true,
                        IsEmailVerified = false,
                        CreatedAt = DateTime.UtcNow
                    };
                    _context.AppUsers.Add(user);
                    await _context.SaveChangesAsync(ct);

                    preparedSession = await _tokenService.PrepareAuthSessionAsync(
                        user,
                        refreshToken,
                        httpResponse,
                        ct);

                    if (transaction != null)
                    {
                        await transaction.CommitAsync(ct);
                    }
                }
                catch
                {
                    _context.ChangeTracker.Clear();
                    throw;
                }
            });
        }
        catch (Exception ex) when (IsUniqueIndexViolation(ex, "IX_AppUsers_Email"))
        {
            throw new AccountAlreadyExistsException();
        }

        if (preparedSession == null)
        {
            throw new InvalidOperationException("The registration session was not prepared.");
        }

        preparedSession.AppendCookieAfterCommit();
        return preparedSession.Response;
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
        var principal = await _microsoftIdTokenValidator(request.IdToken, ct);
        var (tenantId, oid) = ReadMicrosoftIdentity(principal);
        var user = await FindLinkedMicrosoftAccountAsync(oid, tenantId, ct);

        return await _tokenService.GenerateAuthResponseAsync(user, httpResponse, ct);
    }

    internal async Task<AppUser> FindLinkedMicrosoftAccountAsync(
        string objectId,
        string tenantId,
        CancellationToken ct = default)
    {
        var user = await _context.AppUsers
            .FirstOrDefaultAsync(account =>
                account.MicrosoftId == objectId
                && account.MicrosoftTenantId == tenantId,
                ct);

        if (!AccountAccessPolicy.CanAuthenticate(user))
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
            IsEmailVerified = !string.IsNullOrWhiteSpace(user.MicrosoftId),
        };
    }

    public async Task<AuthResponse> LinkMicrosoftAccountAsync(
        int userId,
        LinkMicrosoftRequest request,
        HttpResponse httpResponse,
        CancellationToken ct = default)
    {
        EnsureMicrosoftLoginEnabled();
        var user = await _context.AppUsers
            .AsNoTracking()
            .FirstOrDefaultAsync(account => account.Id == userId, ct);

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

        var verifiedPasswordHash = user.MotDePasseHash!;
        var principal = await _microsoftIdTokenValidator(request.IdToken, ct);
        var (tenantId, oid) = ReadMicrosoftIdentity(principal);

        if (await _context.AppUsers.AnyAsync(
                account => account.MicrosoftId == oid && account.Id != userId,
                ct))
        {
            throw new MicrosoftAccountLinkConflictException(
                "Cette identité Microsoft est déjà liée à un autre compte.");
        }

        var refreshToken = _tokenService.GenerateRefreshToken();
        var refreshTokenHash = _tokenService.HashRefreshTokenForStorage(refreshToken);
        PreparedAuthSession? preparedSession = null;
        var executionStrategy = _context.Database.CreateExecutionStrategy();

        try
        {
            await executionStrategy.ExecuteAsync(async () =>
            {
                _context.ChangeTracker.Clear();
                var currentUser = await _context.AppUsers
                    .FirstOrDefaultAsync(account => account.Id == userId, ct);

                if (!AccountAccessPolicy.CanAuthenticate(currentUser)
                    || currentUser!.AuthProvider != AuthProvider.Local
                    || !string.Equals(
                        currentUser.MotDePasseHash,
                        verifiedPasswordHash,
                        StringComparison.Ordinal))
                {
                    throw new UnauthorizedAccessException("Email ou mot de passe incorrect.");
                }

                if (!string.IsNullOrWhiteSpace(currentUser.MicrosoftId))
                {
                    // A matching session hash confirms a prior attempt committed successfully.
                    var existingSession = await _context.RefreshTokens
                        .AsNoTracking()
                        .FirstOrDefaultAsync(token =>
                            token.UserId == userId
                            && token.TokenHash == refreshTokenHash
                            && token.RevokedAt == null
                            && token.ExpiresAt > DateTime.UtcNow,
                            ct);

                    if (currentUser.MicrosoftId == oid
                        && currentUser.MicrosoftTenantId == tenantId
                        && existingSession != null)
                    {
                        preparedSession = _tokenService.PrepareExistingAuthSession(
                            currentUser,
                            refreshToken,
                            existingSession.ExpiresAt,
                            httpResponse);
                        return;
                    }

                    throw new MicrosoftAccountLinkConflictException(
                        "Ce compte possède déjà une identité Microsoft liée.");
                }

                if (await _context.AppUsers.AnyAsync(
                        account => account.MicrosoftId == oid && account.Id != userId,
                        ct))
                {
                    throw new MicrosoftAccountLinkConflictException(
                        "Cette identité Microsoft est déjà liée à un autre compte.");
                }

                try
                {
                    await using var transaction = _context.Database.IsRelational()
                        ? await _context.Database.BeginTransactionAsync(ct)
                        : null;

                    var now = DateTime.UtcNow;
                    if (_context.Database.IsRelational())
                    {
                        var updatedRows = await _context.AppUsers
                            .Where(account =>
                                account.Id == userId
                                && account.AuthProvider == AuthProvider.Local
                                && account.IsActive
                                && account.MicrosoftId == null
                                && account.MotDePasseHash == verifiedPasswordHash)
                            .ExecuteUpdateAsync(setters => setters
                                .SetProperty(account => account.MicrosoftId, oid)
                                .SetProperty(account => account.MicrosoftTenantId, tenantId)
                                .SetProperty(account => account.IsEmailVerified, true)
                                .SetProperty(account => account.UpdatedAt, now),
                                ct);

                        if (updatedRows != 1)
                        {
                            await _context.Entry(currentUser).ReloadAsync(ct);
                            if (!string.IsNullOrWhiteSpace(currentUser.MicrosoftId))
                            {
                                throw new MicrosoftAccountLinkConflictException(
                                    "Ce compte possède déjà une identité Microsoft liée.");
                            }

                            throw new UnauthorizedAccessException("Email ou mot de passe incorrect.");
                        }

                        await _context.Entry(currentUser).ReloadAsync(ct);
                    }
                    else
                    {
                        currentUser.MicrosoftId = oid;
                        currentUser.MicrosoftTenantId = tenantId;
                        currentUser.IsEmailVerified = true;
                        currentUser.UpdatedAt = now;
                        await _context.SaveChangesAsync(ct);
                    }

                    await _tokenService.RevokeAllUserTokensAsync(userId, ct);
                    preparedSession = await _tokenService.PrepareAuthSessionAsync(
                        currentUser,
                        refreshToken,
                        httpResponse,
                        ct);

                    if (transaction != null)
                    {
                        await transaction.CommitAsync(ct);
                    }
                }
                catch
                {
                    _context.ChangeTracker.Clear();
                    throw;
                }
            });
        }
        catch (Exception ex) when (IsUniqueIndexViolation(ex, "IX_AppUsers_MicrosoftId"))
        {
            throw new MicrosoftAccountLinkConflictException(
                "Cette identité Microsoft est déjà liée à un autre compte.");
        }

        if (preparedSession == null)
        {
            throw new InvalidOperationException("The Microsoft-link session was not prepared.");
        }

        preparedSession.AppendCookieAfterCommit();
        return preparedSession.Response;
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

        var handler = new JwtSecurityTokenHandler
        {
            MapInboundClaims = false
        };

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

    private static (string TenantId, string ObjectId) ReadMicrosoftIdentity(
        ClaimsPrincipal principal)
    {
        var tenantClaim = principal.FindFirst("tid")?.Value;
        var objectIdClaim = principal.FindFirst("oid")?.Value;
        if (!Guid.TryParse(tenantClaim, out var tenantId)
            || tenantId == Guid.Empty
            || !Guid.TryParse(objectIdClaim, out var objectId)
            || objectId == Guid.Empty)
        {
            throw new UnauthorizedAccessException("Identité Microsoft invalide.");
        }

        return (tenantId.ToString("D"), objectId.ToString("D"));
    }

    private static bool IsUniqueIndexViolation(Exception exception, string indexName)
    {
        for (Exception? current = exception; current != null; current = current.InnerException)
        {
            if (current is SqlException sqlException
                && sqlException.Errors.Cast<SqlError>().Any(error =>
                    (error.Number == 2601 || error.Number == 2627)
                    && error.Message.Contains(indexName, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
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