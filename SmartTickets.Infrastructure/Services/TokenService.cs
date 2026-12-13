using System.Data;
using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using SmartTickets.Core.DTOs.Auth;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Core.Interfaces;
using SmartTickets.Core.Security;
using SmartTickets.Infrastructure.Data;
using Microsoft.AspNetCore.Http;

namespace SmartTickets.Infrastructure.Services;

public class TokenService : ITokenService
{
    private readonly AppDbContext _context;
    private readonly IConfiguration _config;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly JwtSecurityTokenHandler _tokenHandler;

    public TokenService(AppDbContext context, IConfiguration config, IHttpContextAccessor httpContextAccessor)
    {
        _context = context;
        _config = config;
        _httpContextAccessor = httpContextAccessor;
        _tokenHandler = new JwtSecurityTokenHandler();
    }

    public string GenerateAccessToken(AppUser user)
    {
        AccountAccessPolicy.EnsureCanAuthenticate(user);

        var secretKey = GetSettingWithEnvironmentOverride(
            "Jwt:SecretKey",
            "SMARTTICKETS_JWT_SECRET",
            string.Empty);
        JwtSigningKeyPolicy.RequireValid(secretKey);

        var issuer = GetSettingWithEnvironmentOverride(
            "Jwt:Issuer",
            "SMARTTICKETS_JWT_ISSUER",
            "SmartTicketsApi");
        var audience = GetSettingWithEnvironmentOverride(
            "Jwt:Audience",
            "SMARTTICKETS_JWT_AUDIENCE",
            "SmartTicketsClient");
        var expirationMinutes = GetBoundedIntegerSetting(
            "Jwt:AccessTokenExpirationMinutes",
            defaultValue: 60,
            minimum: 1,
            maximum: 60);

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secretKey))
        {
            KeyId = "SmartTickets.Jwt"
        };
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),  // COHÉRENT avec /me
            new(JwtRegisteredClaimNames.Email, user.Email),
            new(JwtRegisteredClaimNames.GivenName, user.Prenom),
            new(JwtRegisteredClaimNames.FamilyName, user.Nom),
            new("auth_provider", user.AuthProvider.ToString().ToLower()),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };

        var token = new JwtSecurityToken(
            issuer: issuer,
            audience: audience,
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(expirationMinutes),
            signingCredentials: creds
        );

        return _tokenHandler.WriteToken(token);
    }

    public string GenerateRefreshToken()
    {
        var randomBytes = RandomNumberGenerator.GetBytes(64);
        return Convert.ToBase64String(randomBytes);
    }

    /// <summary>
    /// Génère un couple Access/Refresh token, persiste le hash du refresh en base
    /// et pose le cookie HTTPOnly sur la réponse HTTP.
    /// </summary>
    public async Task<AuthResponse> GenerateAuthResponseAsync(
        AppUser user,
        HttpResponse httpResponse,
        CancellationToken ct = default)
    {
        return await CreateAuthResponseAsync(user, httpResponse, null, ct);
    }

    public string HashRefreshTokenForStorage(string refreshToken) =>
        HashRefreshToken(refreshToken);

    public async Task<PreparedAuthSession> PrepareAuthSessionAsync(
        AppUser user,
        string refreshToken,
        HttpResponse httpResponse,
        CancellationToken ct = default)
    {
        AccountAccessPolicy.EnsureCanAuthenticate(user);
        var httpContext = _httpContextAccessor.HttpContext
            ?? throw new InvalidOperationException("A current HTTP request is required to issue a refresh-token cookie.");
        var now = DateTime.UtcNow;
        var refreshTokenExpiresAt = now.AddDays(GetBoundedIntegerSetting(
            "Jwt:RefreshTokenExpirationDays",
            defaultValue: 7,
            minimum: 1,
            maximum: 30));
        var refreshTokenHash = HashRefreshToken(refreshToken);

        _context.RefreshTokens.Add(new RefreshToken
        {
            UserId = user.Id,
            TokenHash = refreshTokenHash,
            ExpiresAt = refreshTokenExpiresAt,
            CreatedAt = now,
            IpAddress = httpContext.Connection.RemoteIpAddress?.ToString(),
            UserAgent = httpContext.Request.Headers.UserAgent.ToString()
        });
        user.LastLoginAt = now;
        await _context.SaveChangesAsync(ct);

        return CreatePreparedAuthSession(
            user,
            refreshToken,
            refreshTokenExpiresAt,
            httpResponse,
            httpContext,
            now);
    }

    public PreparedAuthSession PrepareExistingAuthSession(
        AppUser user,
        string refreshToken,
        DateTime refreshTokenExpiresAt,
        HttpResponse httpResponse)
    {
        AccountAccessPolicy.EnsureCanAuthenticate(user);
        var httpContext = _httpContextAccessor.HttpContext
            ?? throw new InvalidOperationException("A current HTTP request is required to issue a refresh-token cookie.");

        return CreatePreparedAuthSession(
            user,
            refreshToken,
            refreshTokenExpiresAt,
            httpResponse,
            httpContext,
            DateTime.UtcNow);
    }

    public async Task<AuthResponse> RotateRefreshTokenAsync(
        string refreshToken,
        HttpResponse httpResponse,
        CancellationToken ct = default)
    {
        var tokenHash = HashRefreshToken(refreshToken);
        var storedToken = await _context.RefreshTokens
            .Include(rt => rt.User)
            .FirstOrDefaultAsync(rt => rt.TokenHash == tokenHash, ct);

        if (storedToken == null)
        {
            throw new UnauthorizedAccessException("Refresh token invalide.");
        }

        if (storedToken.RevokedAt != null)
        {
            await RevokeRefreshTokenDescendantsAsync(
                storedToken.ReplacedByTokenHash,
                storedToken.UserId,
                ct);
            throw new UnauthorizedAccessException("Refresh token invalide ou déjà utilisé.");
        }

        if (storedToken.IsExpired)
        {
            throw new UnauthorizedAccessException("Refresh token expiré.");
        }

        if (!AccountAccessPolicy.CanAuthenticate(storedToken.User))
        {
            storedToken.RevokedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(ct);
            throw new UnauthorizedAccessException("Refresh token invalide.");
        }

        return await CreateAuthResponseAsync(
            storedToken.User,
            httpResponse,
            storedToken,
            ct);
    }

    private async Task<AuthResponse> CreateAuthResponseAsync(
        AppUser user,
        HttpResponse httpResponse,
        RefreshToken? previousRefreshToken,
        CancellationToken ct)
    {
        var accessToken = GenerateAccessToken(user);
        var expirationMinutes = GetBoundedIntegerSetting(
            "Jwt:AccessTokenExpirationMinutes",
            defaultValue: 60,
            minimum: 1,
            maximum: 60);

        var refreshTokenPlain = GenerateRefreshToken();
        var refreshTokenHash = HashRefreshToken(refreshTokenPlain);
        var refreshExpirationDays = GetBoundedIntegerSetting(
            "Jwt:RefreshTokenExpirationDays",
            defaultValue: 7,
            minimum: 1,
            maximum: 30);

        // 3. Persister le hash en base
        var httpContext = _httpContextAccessor.HttpContext;
        if (httpContext is null)
        {
            throw new InvalidOperationException("A current HTTP request is required to issue a refresh-token cookie.");
        }

        var now = DateTime.UtcNow;
        var refreshTokenEntity = new RefreshToken
        {
            UserId = user.Id,
            TokenHash = refreshTokenHash,
            ExpiresAt = now.AddDays(refreshExpirationDays),
            CreatedAt = now,
            IpAddress = httpContext.Connection.RemoteIpAddress?.ToString(),
            UserAgent = httpContext.Request.Headers.UserAgent.ToString()
        };

        _context.RefreshTokens.Add(refreshTokenEntity);

        if (previousRefreshToken != null)
        {
            if (previousRefreshToken.RevokedAt != null || previousRefreshToken.ExpiresAt <= now)
            {
                _context.Entry(refreshTokenEntity).State = EntityState.Detached;
                await RevokeRefreshTokenDescendantsAsync(
                    previousRefreshToken.ReplacedByTokenHash,
                    previousRefreshToken.UserId,
                    ct);
                throw new UnauthorizedAccessException("Refresh token invalide ou déjà utilisé.");
            }

            previousRefreshToken.RevokedAt = now;
            previousRefreshToken.ReplacedByTokenHash = refreshTokenHash;
        }

        var previousLastLoginAt = user.LastLoginAt;
        user.LastLoginAt = now;

        try
        {
            await _context.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException) when (previousRefreshToken != null)
        {
            _context.Entry(refreshTokenEntity).State = EntityState.Detached;
            _context.Entry(previousRefreshToken).State = EntityState.Detached;
            user.LastLoginAt = previousLastLoginAt;
            _context.Entry(user).Property(currentUser => currentUser.LastLoginAt).IsModified = false;

            var currentPreviousToken = await _context.RefreshTokens
                .AsNoTracking()
                .FirstOrDefaultAsync(rt => rt.TokenHash == previousRefreshToken.TokenHash, ct);

            if (currentPreviousToken?.RevokedAt != null)
            {
                await RevokeRefreshTokenDescendantsAsync(
                    currentPreviousToken.ReplacedByTokenHash,
                    currentPreviousToken.UserId,
                    ct);
            }

            throw new UnauthorizedAccessException("Refresh token invalide ou déjà utilisé.");
        }

        httpResponse.Cookies.Append(
            "refreshToken",
            refreshTokenPlain,
            RefreshTokenCookieOptions.Create(
                httpContext.Request,
                now.AddDays(refreshExpirationDays)));

        return new AuthResponse
        {
            AccessToken = accessToken,
            ExpiresAt = DateTime.UtcNow.AddMinutes(expirationMinutes),
            User = new UserDto
            {
                Id = user.Id,
                Email = user.Email,
                Nom = user.Nom,
                Prenom = user.Prenom,
                AuthProvider = user.AuthProvider.ToString(),
                IsEmailVerified = !string.IsNullOrWhiteSpace(user.MicrosoftId)
            }
        };
    }

    private PreparedAuthSession CreatePreparedAuthSession(
        AppUser user,
        string refreshToken,
        DateTime refreshTokenExpiresAt,
        HttpResponse httpResponse,
        HttpContext httpContext,
        DateTime now)
    {
        var expirationMinutes = GetBoundedIntegerSetting(
            "Jwt:AccessTokenExpirationMinutes",
            defaultValue: 60,
            minimum: 1,
            maximum: 60);
        var accessToken = GenerateAccessToken(user);
        var response = new AuthResponse
        {
            AccessToken = accessToken,
            ExpiresAt = now.AddMinutes(expirationMinutes),
            User = new UserDto
            {
                Id = user.Id,
                Email = user.Email,
                Nom = user.Nom,
                Prenom = user.Prenom,
                AuthProvider = user.AuthProvider.ToString(),
                IsEmailVerified = !string.IsNullOrWhiteSpace(user.MicrosoftId)
            }
        };

        return new PreparedAuthSession(
            response,
            () => httpResponse.Cookies.Append(
                "refreshToken",
                refreshToken,
                RefreshTokenCookieOptions.Create(httpContext.Request, refreshTokenExpiresAt)));
    }

    public async Task<(AppUser? User, string? Error)> ValidateRefreshTokenAsync(
        string refreshToken,
        CancellationToken ct = default)
    {
        var tokenHash = HashRefreshToken(refreshToken);

        var storedToken = await _context.RefreshTokens
            .Include(rt => rt.User)
            .FirstOrDefaultAsync(rt => rt.TokenHash == tokenHash, ct);

        if (storedToken == null)
            return (null, "Refresh token invalide");

        if (!storedToken.IsActive)
            return (null, "Refresh token expiré ou révoqué");

        if (!AccountAccessPolicy.CanAuthenticate(storedToken.User))
        {
            storedToken.RevokedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(ct);
            return (null, "Refresh token invalide");
        }

        return (storedToken.User, null);
    }

    public async Task<bool> TryRevokeRefreshTokenAsync(
        string refreshToken,
        string? replacedByToken = null,
        CancellationToken ct = default)
    {
        var tokenHash = HashRefreshToken(refreshToken);

        var storedToken = await _context.RefreshTokens
            .FirstOrDefaultAsync(rt => rt.TokenHash == tokenHash, ct);

        if (storedToken == null)
        {
            return false;
        }

        if (storedToken.RevokedAt != null)
        {
            await RevokeRefreshTokenDescendantsAsync(
                storedToken.ReplacedByTokenHash,
                storedToken.UserId,
                ct);
            return false;
        }

        if (storedToken.IsExpired)
        {
            return false;
        }

        storedToken.RevokedAt = DateTime.UtcNow;
        if (!string.IsNullOrEmpty(replacedByToken))
        {
            storedToken.ReplacedByTokenHash = HashRefreshToken(replacedByToken);
        }

        try
        {
            await _context.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            _context.Entry(storedToken).State = EntityState.Detached;
            var currentToken = await _context.RefreshTokens
                .AsNoTracking()
                .FirstOrDefaultAsync(rt => rt.TokenHash == tokenHash, ct);
            if (currentToken?.RevokedAt != null)
            {
                await RevokeRefreshTokenDescendantsAsync(
                    currentToken.ReplacedByTokenHash,
                    currentToken.UserId,
                    ct);
            }

            return false;
        }
    }

    private async Task RevokeRefreshTokenDescendantsAsync(
        string? descendantTokenHash,
        int userId,
        CancellationToken ct)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var descendantHashes = new List<string>();
        var invalidChain = false;
        await using var transaction = _context.Database.IsRelational()
            ? await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct)
            : null;

        try
        {
            while (descendantTokenHash != null)
            {
                if (string.IsNullOrWhiteSpace(descendantTokenHash)
                    || !IsSha256TokenHash(descendantTokenHash))
                {
                    invalidChain = true;
                    break;
                }

                var normalizedHash = descendantTokenHash.ToLowerInvariant();
                if (!visited.Add(normalizedHash))
                {
                    invalidChain = true;
                    break;
                }

                var descendant = await _context.RefreshTokens
                    .AsNoTracking()
                    .FirstOrDefaultAsync(rt => rt.TokenHash == normalizedHash, ct);
                if (descendant == null)
                {
                    invalidChain = true;
                    break;
                }

                if (descendant.UserId != userId)
                {
                    invalidChain = true;
                    break;
                }

                descendantHashes.Add(normalizedHash);
                descendantTokenHash = descendant.ReplacedByTokenHash;
            }

            var now = DateTime.UtcNow;
            if (transaction != null)
            {
                foreach (var tokenHash in descendantHashes)
                {
                    await _context.RefreshTokens
                        .Where(rt => rt.TokenHash == tokenHash
                            && rt.UserId == userId
                            && rt.RevokedAt == null
                            && rt.ExpiresAt > now)
                        .ExecuteUpdateAsync(
                            setters => setters.SetProperty(rt => rt.RevokedAt, now),
                            ct);
                }
            }
            else
            {
                foreach (var tokenHash in descendantHashes)
                {
                    var descendant = await _context.RefreshTokens
                        .FirstOrDefaultAsync(rt => rt.TokenHash == tokenHash, ct);
                    if (descendant != null
                        && descendant.UserId == userId
                        && descendant.RevokedAt == null
                        && !descendant.IsExpired)
                    {
                        descendant.RevokedAt = now;
                    }
                }

                await _context.SaveChangesAsync(ct);
            }

            if (transaction != null)
            {
                await transaction.CommitAsync(ct);
            }
        }
        catch
        {
            if (transaction != null)
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }

            throw;
        }

        if (invalidChain)
        {
            throw new UnauthorizedAccessException("Refresh token invalide ou déjà utilisé.");
        }
    }

    public async Task RevokeAllUserTokensAsync(
        int userId,
        CancellationToken ct = default)
    {
        var revokedAt = DateTime.UtcNow;
        if (_context.Database.IsRelational())
        {
            await _context.RefreshTokens
                .Where(rt => rt.UserId == userId && rt.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(rt => rt.RevokedAt, revokedAt), ct)
                .ConfigureAwait(false);
            return;
        }

        var tokens = await _context.RefreshTokens
            .Where(rt => rt.UserId == userId && rt.RevokedAt == null)
            .ToListAsync(ct);
        foreach (var token in tokens)
        {
            token.RevokedAt = revokedAt;
        }

        await _context.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Hash SHA256 du refresh token pour stockage sécurisé en base.
    /// </summary>
    private static string HashRefreshToken(string token)
    {
        var bytes = Encoding.UTF8.GetBytes(token);
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static bool IsSha256TokenHash(string value) =>
        value.Length == 64 && value.All(Uri.IsHexDigit);

    private string GetSettingWithEnvironmentOverride(
        string configurationKey,
        string environmentKey,
        string fallback)
    {
        var environmentValue = Environment.GetEnvironmentVariable(environmentKey);
        if (!string.IsNullOrWhiteSpace(environmentValue))
        {
            return environmentValue;
        }

        var configurationValue = _config[configurationKey];
        return string.IsNullOrWhiteSpace(configurationValue)
            ? fallback
            : configurationValue;
    }

    private int GetBoundedIntegerSetting(
        string key,
        int defaultValue,
        int minimum,
        int maximum)
    {
        var configuredValue = _config[key];
        if (string.IsNullOrWhiteSpace(configuredValue))
        {
            return defaultValue;
        }

        if (!int.TryParse(configuredValue, out var parsedValue)
            || parsedValue < minimum
            || parsedValue > maximum)
        {
            throw new InvalidOperationException(
                $"{key} must be between {minimum} and {maximum}.");
        }

        return parsedValue;
    }
}
