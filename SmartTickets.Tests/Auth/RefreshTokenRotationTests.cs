using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Core.DTOs.Auth;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.Services;
using Microsoft.AspNetCore.Http;

namespace SmartTickets.Tests.Auth;

public sealed class RefreshTokenRotationTests
{
    private const string JwtSigningSecret = "test-only-signing-key-with-at-least-32-bytes";

    [Fact]
    public async Task Refresh_RotatesTokenAndStoresOnlyItsHash()
    {
        const string initialToken = "initial-refresh-token";
        var fixture = await CreateFixtureAsync(new TokenSeed(initialToken));

        var attempt = await AttemptRefreshAsync(fixture, initialToken);

        Assert.Null(attempt.Error);
        Assert.NotNull(attempt.Response);
        Assert.NotNull(attempt.RefreshToken);
        Assert.Equal(64, Convert.FromBase64String(attempt.RefreshToken).Length);
        new JwtSecurityTokenHandler().ValidateToken(
            attempt.Response!.AccessToken,
            new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = "SmartTicketsApi",
                ValidateAudience = true,
                ValidAudience = "SmartTicketsClient",
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JwtSigningSecret)),
                ValidateLifetime = true,
                ClockSkew = TimeSpan.Zero
            },
            out _);

        var previous = await FindTokenAsync(fixture, initialToken);
        var replacement = await FindTokenAsync(fixture, attempt.RefreshToken);
        Assert.NotNull(previous);
        Assert.NotNull(replacement);
        Assert.NotNull(previous.RevokedAt);
        Assert.Equal(Hash(attempt.RefreshToken), previous.ReplacedByTokenHash);
        Assert.NotEqual(attempt.RefreshToken, previous.ReplacedByTokenHash);
        Assert.True(replacement.IsActive);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task Refresh_RejectsAndRevokesTokenForIneligibleAccount(
        bool isActive,
        bool isEmailVerified)
    {
        const string refreshToken = "ineligible-account-refresh-token";
        var fixture = await CreateFixtureAsync(
            isActive,
            isEmailVerified,
            new TokenSeed(refreshToken));

        var attempt = await AttemptRefreshAsync(fixture, refreshToken);

        Assert.IsType<UnauthorizedAccessException>(attempt.Error);
        Assert.Contains("refreshToken=;", attempt.SetCookie, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull((await FindTokenAsync(fixture, refreshToken))?.RevokedAt);
    }

    [Fact]
    public async Task ValidateRefreshToken_RevokesTokenForIneligibleAccount()
    {
        const string refreshToken = "invalid-account-validation-token";
        var fixture = await CreateFixtureAsync(
            isActive: false,
            isEmailVerified: true,
            new TokenSeed(refreshToken));
        await using var context = new AppDbContext(fixture.Options);
        var service = new TokenService(context, CreateConfiguration(), new HttpContextAccessor());

        var result = await service.ValidateRefreshTokenAsync(refreshToken);

        Assert.Null(result.User);
        Assert.NotNull(result.Error);
        Assert.NotNull((await FindTokenAsync(fixture, refreshToken))?.RevokedAt);
    }

    [Fact]
    public async Task ReusingRotatedToken_RevokesReplacementAndClearsCookie()
    {
        const string initialToken = "replayed-refresh-token";
        var fixture = await CreateFixtureAsync(new TokenSeed(initialToken));
        var rotation = await AttemptRefreshAsync(fixture, initialToken);
        Assert.Null(rotation.Error);
        Assert.NotNull(rotation.RefreshToken);

        var replay = await AttemptRefreshAsync(fixture, initialToken);

        Assert.IsType<UnauthorizedAccessException>(replay.Error);
        Assert.Contains("refreshToken=;", replay.SetCookie, StringComparison.OrdinalIgnoreCase);
        var replacement = await FindTokenAsync(fixture, rotation.RefreshToken);
        Assert.NotNull(replacement);
        Assert.NotNull(replacement.RevokedAt);
    }

    [Fact]
    public async Task ReusingRotatedToken_DoesNotRevokeIndependentUserSession()
    {
        const string initialToken = "first-device-refresh-token";
        const string independentToken = "second-device-refresh-token";
        var fixture = await CreateFixtureAsync(
            new TokenSeed(initialToken),
            new TokenSeed(independentToken));
        var rotation = await AttemptRefreshAsync(fixture, initialToken);
        Assert.Null(rotation.Error);
        Assert.NotNull(rotation.RefreshToken);

        var replay = await AttemptRefreshAsync(fixture, initialToken);

        Assert.IsType<UnauthorizedAccessException>(replay.Error);
        var replacement = await FindTokenAsync(fixture, rotation.RefreshToken);
        var independent = await FindTokenAsync(fixture, independentToken);
        Assert.NotNull(replacement?.RevokedAt);
        Assert.NotNull(independent);
        Assert.True(independent.IsActive);
    }

    [Fact]
    public async Task ReplayingEarlierToken_RevokesAllActiveDescendantsInItsFamily()
    {
        const string firstToken = "first-family-token";
        const string secondToken = "second-family-token";
        const string currentToken = "current-family-token";
        const string independentToken = "independent-family-token";
        var fixture = await CreateFixtureAsync(
            new TokenSeed(
                firstToken,
                RevokedAt: DateTime.UtcNow,
                ReplacedByTokenHash: Hash(secondToken)),
            new TokenSeed(
                secondToken,
                RevokedAt: DateTime.UtcNow,
                ReplacedByTokenHash: Hash(currentToken)),
            new TokenSeed(currentToken),
            new TokenSeed(independentToken));

        var replay = await AttemptRefreshAsync(fixture, firstToken);

        Assert.IsType<UnauthorizedAccessException>(replay.Error);
        Assert.NotNull((await FindTokenAsync(fixture, currentToken))?.RevokedAt);
        Assert.True((await FindTokenAsync(fixture, independentToken))?.IsActive);
    }

    [Fact]
    public async Task ReplayingTokenWithCyclicReplacementChain_RejectsAndRevokesKnownDescendants()
    {
        const string firstToken = "cyclic-family-root";
        const string childToken = "cyclic-family-child";
        var fixture = await CreateFixtureAsync(
            new TokenSeed(
                firstToken,
                RevokedAt: DateTime.UtcNow,
                ReplacedByTokenHash: Hash(childToken)),
            new TokenSeed(
                childToken,
                ReplacedByTokenHash: Hash(firstToken)));

        var replay = await AttemptRefreshAsync(fixture, firstToken);

        Assert.IsType<UnauthorizedAccessException>(replay.Error);
        Assert.Contains("refreshToken=;", replay.SetCookie, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull((await FindTokenAsync(fixture, childToken))?.RevokedAt);
    }

    [Fact]
    public async Task ReplayingTokenWithMissingReplacement_RejectsAndRevokesKnownDescendants()
    {
        const string firstToken = "missing-link-family-root";
        const string childToken = "missing-link-family-child";
        var fixture = await CreateFixtureAsync(
            new TokenSeed(
                firstToken,
                RevokedAt: DateTime.UtcNow,
                ReplacedByTokenHash: Hash(childToken)),
            new TokenSeed(
                childToken,
                ReplacedByTokenHash: Hash("missing-family-token")));

        var replay = await AttemptRefreshAsync(fixture, firstToken);

        Assert.IsType<UnauthorizedAccessException>(replay.Error);
        Assert.Contains("refreshToken=;", replay.SetCookie, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull((await FindTokenAsync(fixture, childToken))?.RevokedAt);
    }

    [Fact]
    public async Task ReplayingTokenWithEmptyReplacementHash_IsRejectedAndCookieCleared()
    {
        const string refreshToken = "empty-replacement-hash";
        var fixture = await CreateFixtureAsync(
            new TokenSeed(
                refreshToken,
                RevokedAt: DateTime.UtcNow,
                ReplacedByTokenHash: string.Empty));

        var replay = await AttemptRefreshAsync(fixture, refreshToken);

        Assert.IsType<UnauthorizedAccessException>(replay.Error);
        Assert.Contains("refreshToken=;", replay.SetCookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ReplayingTokenWithCrossUserReplacement_DoesNotRevokeOtherUserToken()
    {
        const string firstToken = "cross-user-family-root";
        const string childToken = "cross-user-family-child";
        const string otherUserToken = "other-user-refresh-token";
        var fixture = await CreateFixtureAsync(
            new TokenSeed(
                firstToken,
                RevokedAt: DateTime.UtcNow,
                ReplacedByTokenHash: Hash(childToken)),
            new TokenSeed(
                childToken,
                ReplacedByTokenHash: Hash(otherUserToken)));

        int otherUserId;
        await using (var context = new AppDbContext(fixture.Options))
        {
            var otherUser = new AppUser
            {
                Email = "other-user@example.test",
                Nom = "Other",
                Prenom = "User",
                AuthProvider = AuthProvider.Local,
                IsActive = true,
                IsEmailVerified = true
            };
            context.AppUsers.Add(otherUser);
            await context.SaveChangesAsync();
            otherUserId = otherUser.Id;
            context.RefreshTokens.Add(new RefreshToken
            {
                UserId = otherUserId,
                TokenHash = Hash(otherUserToken),
                ExpiresAt = DateTime.UtcNow.AddDays(1)
            });
            await context.SaveChangesAsync();
        }

        var replay = await AttemptRefreshAsync(fixture, firstToken);

        Assert.IsType<UnauthorizedAccessException>(replay.Error);
        Assert.Contains("refreshToken=;", replay.SetCookie, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull((await FindTokenAsync(fixture, childToken))?.RevokedAt);
        await using var verifyContext = new AppDbContext(fixture.Options);
        var otherUserRefreshToken = await verifyContext.RefreshTokens
            .AsNoTracking()
            .SingleAsync(token => token.UserId == otherUserId);
        Assert.True(otherUserRefreshToken.IsActive);
    }

    [Fact]
    public async Task SimultaneousRefreshAttempts_RevokeWinningFamilyOnly()
    {
        const string initialToken = "concurrent-refresh-token";
        const string independentToken = "concurrent-independent-session";
        var fixture = await CreateFixtureAsync(
            new TokenSeed(initialToken),
            new TokenSeed(independentToken));

        var attempts = await Task.WhenAll(
            AttemptRefreshAsync(fixture, initialToken),
            AttemptRefreshAsync(fixture, initialToken));

        Assert.Single(attempts, attempt => attempt.Error == null);
        Assert.Single(attempts, attempt => attempt.Error is UnauthorizedAccessException);

        await using var context = new AppDbContext(fixture.Options);
        var activeTokens = await context.RefreshTokens
            .Where(token => token.UserId == fixture.UserId
                && token.RevokedAt == null
                && token.ExpiresAt > DateTime.UtcNow)
            .ToListAsync();
        Assert.Single(activeTokens);
        Assert.Equal(Hash(independentToken), activeTokens[0].TokenHash);
    }

    [Fact]
    public async Task ConcurrentRevocation_HasOnlyOneWinner()
    {
        const string refreshToken = "single-use-refresh-token";
        var fixture = await CreateFixtureAsync(new TokenSeed(refreshToken));

        var results = await Task.WhenAll(
            Task.Run(() => TryRevokeAsync(fixture, refreshToken)),
            Task.Run(() => TryRevokeAsync(fixture, refreshToken)));

        Assert.Single(results, result => result);
        Assert.Single(results, result => !result);
    }

    [Fact]
    public async Task ExpiredOrRevokedUnlinkedToken_DoesNotRevokeAnotherSession()
    {
        const string expiredToken = "expired-refresh-token";
        const string revokedToken = "revoked-refresh-token";
        const string independentToken = "unrelated-active-session";

        var expiredFixture = await CreateFixtureAsync(
            new TokenSeed(expiredToken, DateTime.UtcNow.AddMinutes(-1)),
            new TokenSeed(independentToken));
        var expiredAttempt = await AttemptRefreshAsync(expiredFixture, expiredToken);
        Assert.IsType<UnauthorizedAccessException>(expiredAttempt.Error);
        var independentAfterExpiry = await FindTokenAsync(expiredFixture, independentToken);
        Assert.True(independentAfterExpiry?.IsActive);

        var revokedFixture = await CreateFixtureAsync(
            new TokenSeed(revokedToken, RevokedAt: DateTime.UtcNow),
            new TokenSeed(independentToken));
        var revokedAttempt = await AttemptRefreshAsync(revokedFixture, revokedToken);
        Assert.IsType<UnauthorizedAccessException>(revokedAttempt.Error);
        var independentAfterReplay = await FindTokenAsync(revokedFixture, independentToken);
        Assert.True(independentAfterReplay?.IsActive);
    }

    [Fact]
    public async Task Logout_RevokesCurrentTokenAndClearsSecureCookie()
    {
        const string refreshToken = "logout-refresh-token";
        var fixture = await CreateFixtureAsync(new TokenSeed(refreshToken));
        var request = CreateRequest(refreshToken);
        await using var context = new AppDbContext(fixture.Options);
        var authService = CreateAuthService(context, request);

        await authService.LogoutAsync(request.Request, request.Response);

        var storedToken = await FindTokenAsync(fixture, refreshToken);
        Assert.NotNull(storedToken?.RevokedAt);
        Assert.Contains("refreshToken=;", request.Response.Headers.SetCookie.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("; secure", request.Response.Headers.SetCookie.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("; httponly", request.Response.Headers.SetCookie.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LogoutWithStaleRotatedCookie_RevokesDescendantAndClearsCookie()
    {
        const string initialToken = "stale-logout-refresh-token";
        var fixture = await CreateFixtureAsync(new TokenSeed(initialToken));
        var rotation = await AttemptRefreshAsync(fixture, initialToken);
        Assert.Null(rotation.Error);
        Assert.NotNull(rotation.RefreshToken);

        var request = CreateRequest(initialToken);
        await using var context = new AppDbContext(fixture.Options);
        var authService = CreateAuthService(context, request);
        await authService.LogoutAsync(request.Request, request.Response);

        var replacement = await FindTokenAsync(fixture, rotation.RefreshToken);
        Assert.NotNull(replacement?.RevokedAt);
        Assert.Contains("refreshToken=;", request.Response.Headers.SetCookie.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LogoutWithCyclicStaleCookie_ClearsCookieWhenChainIsRejected()
    {
        const string firstToken = "cyclic-logout-root";
        const string childToken = "cyclic-logout-child";
        var fixture = await CreateFixtureAsync(
            new TokenSeed(
                firstToken,
                RevokedAt: DateTime.UtcNow,
                ReplacedByTokenHash: Hash(childToken)),
            new TokenSeed(
                childToken,
                ReplacedByTokenHash: Hash(firstToken)));

        var request = CreateRequest(firstToken);
        await using var context = new AppDbContext(fixture.Options);
        var authService = CreateAuthService(context, request);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            authService.LogoutAsync(request.Request, request.Response));

        Assert.Contains("refreshToken=;", request.Response.Headers.SetCookie.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.NotNull((await FindTokenAsync(fixture, childToken))?.RevokedAt);
    }

    private static Task<Fixture> CreateFixtureAsync(params TokenSeed[] tokens) =>
        CreateFixtureAsync(isActive: true, isEmailVerified: true, tokens);

    private static async Task<Fixture> CreateFixtureAsync(
        bool isActive,
        bool isEmailVerified,
        params TokenSeed[] tokens)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var context = new AppDbContext(options);
        var user = new AppUser
        {
            Email = "rotation@example.test",
            Nom = "Rotation",
            Prenom = "Test",
            AuthProvider = AuthProvider.Local,
            IsActive = isActive,
            IsEmailVerified = isEmailVerified
        };
        context.AppUsers.Add(user);
        await context.SaveChangesAsync();

        foreach (var token in tokens)
        {
            context.RefreshTokens.Add(new RefreshToken
            {
                UserId = user.Id,
                TokenHash = Hash(token.Raw),
                ExpiresAt = token.ExpiresAt ?? DateTime.UtcNow.AddDays(1),
                RevokedAt = token.RevokedAt,
                ReplacedByTokenHash = token.ReplacedByTokenHash
            });
        }

        await context.SaveChangesAsync();
        return new Fixture(options, user.Id);
    }

    private static async Task<RefreshAttempt> AttemptRefreshAsync(Fixture fixture, string token)
    {
        await using var context = new AppDbContext(fixture.Options);
        var request = CreateRequest(token);
        var authService = CreateAuthService(context, request);

        try
        {
            var response = await authService.RefreshTokenAsync(request.Request, request.Response);
            return new RefreshAttempt(response, ExtractRefreshToken(request.Response), SetCookieHeader(request.Response), null);
        }
        catch (UnauthorizedAccessException ex)
        {
            return new RefreshAttempt(null, null, SetCookieHeader(request.Response), ex);
        }
    }

    private static AuthService CreateAuthService(AppDbContext context, DefaultHttpContext httpContext)
    {
        var configuration = CreateConfiguration();
        var tokenService = new TokenService(
            context,
            configuration,
            new HttpContextAccessor { HttpContext = httpContext });
        return new AuthService(
            context,
            tokenService,
            configuration,
            new InMemoryTokenReplayCache(
                new MemoryCache(new MemoryCacheOptions()),
                TimeSpan.FromMinutes(5)));
    }

    private static DefaultHttpContext CreateRequest(string token)
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Headers.Cookie = $"refreshToken={token}";
        return context;
    }

    private static IConfiguration CreateConfiguration() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:SecretKey"] = JwtSigningSecret,
                ["Jwt:Issuer"] = "SmartTicketsApi",
                ["Jwt:Audience"] = "SmartTicketsClient",
                ["Jwt:AccessTokenExpirationMinutes"] = "15",
                ["Jwt:RefreshTokenExpirationDays"] = "7"
            })
            .Build();

    private static async Task<RefreshToken?> FindTokenAsync(Fixture fixture, string rawToken)
    {
        await using var context = new AppDbContext(fixture.Options);
        return await context.RefreshTokens
            .AsNoTracking()
            .FirstOrDefaultAsync(token => token.TokenHash == Hash(rawToken));
    }

    private static async Task<bool> TryRevokeAsync(Fixture fixture, string rawToken)
    {
        await using var context = new AppDbContext(fixture.Options);
        var service = new TokenService(
            context,
            CreateConfiguration(),
            new HttpContextAccessor());
        return await service.TryRevokeRefreshTokenAsync(rawToken);
    }

    private static string ExtractRefreshToken(HttpResponse response)
    {
        var cookie = response.Headers.SetCookie
            .SelectMany(value => value!.Split('\n'))
            .FirstOrDefault(value => value.StartsWith("refreshToken=", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(cookie);
        var value = cookie["refreshToken=".Length..]
            .Split(';', 2)[0]
            .Trim()
            .Trim('"');
        return Uri.UnescapeDataString(value);
    }

    private static string SetCookieHeader(HttpResponse response) =>
        string.Join("\n", response.Headers.SetCookie.ToArray());

    private static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    private sealed record Fixture(DbContextOptions<AppDbContext> Options, int UserId);

    private sealed record TokenSeed(
        string Raw,
        DateTime? ExpiresAt = null,
        DateTime? RevokedAt = null,
        string? ReplacedByTokenHash = null);

    private sealed record RefreshAttempt(
        AuthResponse? Response,
        string? RefreshToken,
        string SetCookie,
        UnauthorizedAccessException? Error);
}
