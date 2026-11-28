using System.Security.Cryptography;
using System.Text;
using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.Services;

namespace SmartTickets.Tests.Integration;

public sealed class SqlServerRefreshTokenRotationTests
{
    private const string TestConnectionVariable = "SMARTTICKETS_TEST_SQLSERVER";

    [SqlServerIntegrationFact]
    public async Task ConcurrentRotation_AllowsOneUseAndRevokesTheDescendant()
    {
        var rootToken = NewRawToken();
        await WithTestUserAsync(
            [new TokenSeed(rootToken)],
            async user =>
            {
                var attempts = await Task.WhenAll(
                    AttemptRotationAsync(user.Options, rootToken),
                    AttemptRotationAsync(user.Options, rootToken));

                Assert.Single(attempts, attempt => attempt.Error is null);
                Assert.Single(attempts, attempt => attempt.Error is UnauthorizedAccessException);

                await using var verify = new AppDbContext(user.Options);
                var root = await verify.RefreshTokens.AsNoTracking()
                    .SingleAsync(token => token.TokenHash == Hash(rootToken));
                Assert.NotNull(root.RevokedAt);
                Assert.NotNull(root.ReplacedByTokenHash);

                var descendant = await verify.RefreshTokens.AsNoTracking()
                    .SingleAsync(token => token.TokenHash == root.ReplacedByTokenHash);
                Assert.NotNull(descendant.RevokedAt);
            });
    }

    [SqlServerIntegrationFact]
    public async Task ReusingRotatedToken_RevokesItsSessionButPreservesIndependentSession()
    {
        var rootToken = NewRawToken();
        var independentToken = NewRawToken();
        await WithTestUserAsync(
            [new TokenSeed(rootToken), new TokenSeed(independentToken)],
            async user =>
            {
                var rotation = await AttemptRotationAsync(user.Options, rootToken);
                Assert.Null(rotation.Error);
                Assert.False(string.IsNullOrWhiteSpace(rotation.ReplacementToken));

                var replay = await AttemptRotationAsync(user.Options, rootToken);
                Assert.IsType<UnauthorizedAccessException>(replay.Error);

                await using var verify = new AppDbContext(user.Options);
                var replacement = await verify.RefreshTokens.AsNoTracking()
                    .SingleAsync(token => token.TokenHash == Hash(rotation.ReplacementToken!));
                var independent = await verify.RefreshTokens.AsNoTracking()
                    .SingleAsync(token => token.TokenHash == Hash(independentToken));
                Assert.NotNull(replacement.RevokedAt);
                Assert.Null(independent.RevokedAt);
                Assert.True(independent.IsActive);
            });
    }

    [SqlServerIntegrationFact]
    public async Task ReplayingOldChainToken_RevokesEveryDescendantAndNotAnotherChain()
    {
        var rootToken = NewRawToken();
        var childToken = NewRawToken();
        var grandchildToken = NewRawToken();
        var independentToken = NewRawToken();
        await WithTestUserAsync(
            [
                new TokenSeed(rootToken, DateTime.UtcNow, Hash(childToken)),
                new TokenSeed(childToken, DateTime.UtcNow, Hash(grandchildToken)),
                new TokenSeed(grandchildToken),
                new TokenSeed(independentToken)
            ],
            async user =>
            {
                var replay = await AttemptRotationAsync(user.Options, rootToken);
                Assert.IsType<UnauthorizedAccessException>(replay.Error);

                await using var verify = new AppDbContext(user.Options);
                var grandchild = await verify.RefreshTokens.AsNoTracking()
                    .SingleAsync(token => token.TokenHash == Hash(grandchildToken));
                var independent = await verify.RefreshTokens.AsNoTracking()
                    .SingleAsync(token => token.TokenHash == Hash(independentToken));
                Assert.NotNull(grandchild.RevokedAt);
                Assert.Null(independent.RevokedAt);
                Assert.True(independent.IsActive);
            });
    }

    [SqlServerIntegrationFact]
    public async Task RevokedAtConcurrencyToken_RejectsAStaleSecondUpdate()
    {
        var token = NewRawToken();
        await WithTestUserAsync(
            [new TokenSeed(token)],
            async user =>
            {
                await using var first = new AppDbContext(user.Options);
                await using var second = new AppDbContext(user.Options);
                var firstCopy = await first.RefreshTokens.SingleAsync(row => row.TokenHash == Hash(token));
                var secondCopy = await second.RefreshTokens.SingleAsync(row => row.TokenHash == Hash(token));
                var firstRevokedAt = DateTime.UtcNow;
                firstCopy.RevokedAt = firstRevokedAt;
                secondCopy.RevokedAt = firstRevokedAt.AddTicks(1);

                await first.SaveChangesAsync();
                await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());

                await using var verify = new AppDbContext(user.Options);
                var persisted = await verify.RefreshTokens.AsNoTracking()
                    .SingleAsync(row => row.TokenHash == Hash(token));
                Assert.Equal(firstRevokedAt, persisted.RevokedAt);
            });
    }

    private static async Task WithTestUserAsync(
        IReadOnlyList<TokenSeed> seeds,
        Func<TestUser, Task> test)
    {
        var options = GetOptions();
        await VerifyRequiredSchemaAsync(options);

        var email = $"refresh-token-test-{Guid.NewGuid():N}@example.invalid";
        var userId = 0;
        var userCreated = false;
        try
        {
            await using (var context = new AppDbContext(options))
            {
                var user = new AppUser
                {
                    Email = email,
                    Nom = "Integration",
                    Prenom = "RefreshToken",
                    AuthProvider = AuthProvider.Local,
                    IsActive = true,
                    IsEmailVerified = true,
                    CreatedAt = DateTime.UtcNow
                };
                context.AppUsers.Add(user);
                await context.SaveChangesAsync();
                userId = user.Id;
                userCreated = true;

                foreach (var seed in seeds)
                {
                    context.RefreshTokens.Add(CreateToken(
                        user.Id,
                        seed.RawToken,
                        seed.RevokedAt,
                        seed.ReplacedByTokenHash));
                }

                await context.SaveChangesAsync();
            }

            await test(new TestUser(options, userId));
        }
        finally
        {
            if (userCreated)
            {
                await using var cleanup = new AppDbContext(options);
                await cleanup.RefreshTokens
                    .Where(token => token.UserId == userId)
                    .ExecuteDeleteAsync();
                await cleanup.AppUsers
                    .Where(user => user.Id == userId)
                    .ExecuteDeleteAsync();
            }
        }
    }

    private static DbContextOptions<AppDbContext> GetOptions()
    {
        var connectionString = Environment.GetEnvironmentVariable(TestConnectionVariable);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"{TestConnectionVariable} is unset; SQL Server integration tests require an explicitly configured local test database.");
        }

        var validated = SqlServerTestConnectionStringValidator.Validate(connectionString);
        return new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(validated.ConnectionString)
            .Options;
    }

    private static async Task VerifyRequiredSchemaAsync(DbContextOptions<AppDbContext> options)
    {
        await using var context = new AppDbContext(options);
        await SqlServerRefreshTokenSchemaVerifier.VerifyAsync(context);
    }

    private static async Task<RefreshAttempt> AttemptRotationAsync(
        DbContextOptions<AppDbContext> options,
        string rawToken)
    {
        await using var context = new AppDbContext(options);
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Scheme = "https";
        var service = new TokenService(
            context,
            CreateConfiguration(),
            new HttpContextAccessor { HttpContext = httpContext });

        try
        {
            await service.RotateRefreshTokenAsync(rawToken, httpContext.Response);
            var cookie = httpContext.Response.Headers.SetCookie.ToString();
            var value = cookie.Split(';', 2)[0];
            const string cookiePrefix = "refreshToken=";
            if (!value.StartsWith(cookiePrefix, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Refresh-token rotation did not issue the expected test response cookie.");
            }

            var replacementToken = WebUtility.UrlDecode(value[cookiePrefix.Length..]);
            return new RefreshAttempt(replacementToken, null);
        }
        catch (UnauthorizedAccessException exception)
        {
            return new RefreshAttempt(null, exception);
        }
    }

    private static IConfiguration CreateConfiguration() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:SecretKey"] = "sql-integration-test-signing-key-with-at-least-32-bytes",
                ["Jwt:Issuer"] = "SmartTicketsApi",
                ["Jwt:Audience"] = "SmartTicketsClient",
                ["Jwt:AccessTokenExpirationMinutes"] = "15",
                ["Jwt:RefreshTokenExpirationDays"] = "7"
            })
            .Build();

    private static RefreshToken CreateToken(
        int userId,
        string rawToken,
        DateTime? revokedAt = null,
        string? replacedByTokenHash = null) =>
        new()
        {
            UserId = userId,
            TokenHash = Hash(rawToken),
            ExpiresAt = DateTime.UtcNow.AddDays(1),
            CreatedAt = DateTime.UtcNow,
            RevokedAt = revokedAt,
            ReplacedByTokenHash = replacedByTokenHash
        };

    private static string NewRawToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private sealed record TestUser(DbContextOptions<AppDbContext> Options, int Id);

    private sealed record TokenSeed(
        string RawToken,
        DateTime? RevokedAt = null,
        string? ReplacedByTokenHash = null);

    private sealed record RefreshAttempt(string? ReplacementToken, Exception? Error);
}

public sealed class SqlServerIntegrationFactAttribute : FactAttribute
{
    public SqlServerIntegrationFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(
                Environment.GetEnvironmentVariable("SMARTTICKETS_TEST_SQLSERVER")))
        {
            Skip = "SMARTTICKETS_TEST_SQLSERVER is unset; these tests write user and refresh-token rows and require the dedicated SmartTickets_RefreshTokenTests database, never db_helpdesk.";
        }
    }
}
