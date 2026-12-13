using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SmartTickets.Core.DTOs.Auth;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Core.Exceptions;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.Services;

namespace SmartTickets.Tests.Integration;

public sealed class SqlServerAuthLifecycleTests
{
    private const string TestConnectionVariable = "SMARTTICKETS_TEST_SQLSERVER";
    private const string TenantId = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";
    private const string ObjectId = "11111111-1111-1111-1111-111111111111";

    [SqlServerIntegrationFact]
    public async Task RegistrationFailure_RollsBackAccountAndRefreshToken()
    {
        var options = CreateRetryingOptions();
        await VerifyRequiredSchemaAsync(options);
        var email = $"auth-register-{Guid.NewGuid():N}@example.invalid";
        var httpContext = CreateHttpContext();

        try
        {
            await using (var context = new AppDbContext(options))
            {
                var authService = new AuthService(
                    context,
                    CreateTokenService(context, httpContext, validSigningKey: false),
                    CreateConfiguration(validSigningKey: false));

                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    authService.RegisterAsync(
                        new RegisterRequest
                        {
                            Email = email,
                            Password = "Password123!",
                            Nom = "Test",
                            Prenom = "Registration",
                            TermsAccepted = true
                        },
                        httpContext.Response));
            }

            await using var verify = new AppDbContext(options);
            Assert.False(await verify.AppUsers.AnyAsync(user => user.Email == email));
            Assert.False(await verify.RefreshTokens.AnyAsync(token =>
                token.User.Email == email));
            Assert.False(httpContext.Response.Headers.ContainsKey("Set-Cookie"));
        }
        finally
        {
            await DeleteUserByEmailAsync(options, email);
        }
    }

    [SqlServerIntegrationFact]
    public async Task LinkFailure_RollsBackIdentityAndRefreshTokenRevocation()
    {
        var options = CreateRetryingOptions();
        await VerifyRequiredSchemaAsync(options);
        var email = $"auth-link-rollback-{Guid.NewGuid():N}@example.invalid";
        var userId = 0;
        const string oldRefreshToken = "auth-link-rollback-existing-refresh-token";
        var passwordHash = BCrypt.Net.BCrypt.HashPassword("Password123!", 10);

        try
        {
            await using (var context = new AppDbContext(options))
            {
                var user = new AppUser
                {
                    Email = email,
                    Nom = "Test",
                    Prenom = "LinkRollback",
                    MotDePasseHash = passwordHash,
                    AuthProvider = AuthProvider.Local,
                    IsActive = true,
                    IsEmailVerified = false,
                    CreatedAt = DateTime.UtcNow
                };
                context.AppUsers.Add(user);
                await context.SaveChangesAsync();
                userId = user.Id;
                context.RefreshTokens.Add(CreateRefreshToken(userId, oldRefreshToken));
                await context.SaveChangesAsync();
            }

            var httpContext = CreateHttpContext();
            await using (var context = new AppDbContext(options))
            {
                var authService = CreateAuthService(
                    context,
                    httpContext,
                    validSigningKey: false,
                    CreateMicrosoftPrincipal());

                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    authService.LinkMicrosoftAccountAsync(
                        userId,
                        new LinkMicrosoftRequest
                        {
                            CurrentPassword = "Password123!",
                            IdToken = "validated-test-token"
                        },
                        httpContext.Response));
            }

            await using var verify = new AppDbContext(options);
            var persistedUser = await verify.AppUsers.SingleAsync(user => user.Id == userId);
            var persistedOldToken = await verify.RefreshTokens.SingleAsync(token =>
                token.TokenHash == Hash(oldRefreshToken));
            Assert.Null(persistedUser.MicrosoftId);
            Assert.Null(persistedUser.MicrosoftTenantId);
            Assert.False(persistedUser.IsEmailVerified);
            Assert.Equal(passwordHash, persistedUser.MotDePasseHash);
            Assert.Null(persistedOldToken.RevokedAt);
            Assert.Single(await verify.RefreshTokens.Where(token => token.UserId == userId).ToListAsync());
            Assert.False(httpContext.Response.Headers.ContainsKey("Set-Cookie"));
        }
        finally
        {
            if (userId != 0)
            {
                await DeleteUserAsync(options, userId);
            }
        }
    }

    [SqlServerIntegrationFact]
    public async Task ConcurrentLinks_AllowOneConditionalUpdateAndOneSession()
    {
        var options = CreateRetryingOptions();
        await VerifyRequiredSchemaAsync(options);
        var email = $"auth-link-concurrent-{Guid.NewGuid():N}@example.invalid";
        var userId = 0;
        const string oldRefreshToken = "auth-link-concurrent-existing-refresh-token";

        try
        {
            await using (var context = new AppDbContext(options))
            {
                var user = new AppUser
                {
                    Email = email,
                    Nom = "Test",
                    Prenom = "LinkConcurrent",
                    MotDePasseHash = BCrypt.Net.BCrypt.HashPassword("Password123!", 10),
                    AuthProvider = AuthProvider.Local,
                    IsActive = true,
                    IsEmailVerified = false,
                    CreatedAt = DateTime.UtcNow
                };
                context.AppUsers.Add(user);
                await context.SaveChangesAsync();
                userId = user.Id;
                context.RefreshTokens.Add(CreateRefreshToken(userId, oldRefreshToken));
                await context.SaveChangesAsync();
            }

            var attempts = await Task.WhenAll(
                AttemptLinkAsync(options, userId),
                AttemptLinkAsync(options, userId));

            Assert.Single(attempts, error => error == null);
            Assert.Single(attempts, error => error is MicrosoftAccountLinkConflictException);

            await using var verify = new AppDbContext(options);
            var linkedUser = await verify.AppUsers.SingleAsync(user => user.Id == userId);
            Assert.Equal(ObjectId, linkedUser.MicrosoftId);
            Assert.Equal(TenantId, linkedUser.MicrosoftTenantId);
            Assert.True(linkedUser.IsEmailVerified);
            var tokens = await verify.RefreshTokens
                .Where(token => token.UserId == userId)
                .ToListAsync();
            Assert.Equal(2, tokens.Count);
            Assert.Single(tokens, token => token.IsActive);
            Assert.Single(tokens, token => token.IsRevoked);
        }
        finally
        {
            if (userId != 0)
            {
                await DeleteUserAsync(options, userId);
            }
        }
    }

    private static async Task<Exception?> AttemptLinkAsync(
        DbContextOptions<AppDbContext> options,
        int userId)
    {
        await using var context = new AppDbContext(options);
        var httpContext = CreateHttpContext();
        var authService = CreateAuthService(
            context,
            httpContext,
            validSigningKey: true,
            CreateMicrosoftPrincipal());

        try
        {
            await authService.LinkMicrosoftAccountAsync(
                userId,
                new LinkMicrosoftRequest
                {
                    CurrentPassword = "Password123!",
                    IdToken = "validated-test-token"
                },
                httpContext.Response);
            return null;
        }
        catch (MicrosoftAccountLinkConflictException exception)
        {
            return exception;
        }
    }

    private static AuthService CreateAuthService(
        AppDbContext context,
        HttpContext httpContext,
        bool validSigningKey,
        ClaimsPrincipal principal)
    {
        var configuration = CreateConfiguration(validSigningKey);
        return new AuthService(
            context,
            CreateTokenService(context, httpContext, validSigningKey),
            configuration,
            null,
            (_, _) => Task.FromResult(principal));
    }

    private static TokenService CreateTokenService(
        AppDbContext context,
        HttpContext httpContext,
        bool validSigningKey) =>
        new(
            context,
            CreateConfiguration(validSigningKey),
            new HttpContextAccessor { HttpContext = httpContext });

    private static IConfiguration CreateConfiguration(bool validSigningKey) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:BCryptWorkFactor"] = "10",
                ["AzureAd:Enabled"] = "true",
                ["AzureAd:ClientId"] = "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb",
                ["AzureAd:TenantId"] = TenantId,
                ["Jwt:SecretKey"] = validSigningKey
                    ? "sql-integration-test-signing-key-with-at-least-32-bytes"
                    : "invalid",
                ["Jwt:Issuer"] = "SmartTicketsApi",
                ["Jwt:Audience"] = "SmartTicketsClient",
                ["Jwt:AccessTokenExpirationMinutes"] = "15",
                ["Jwt:RefreshTokenExpirationDays"] = "7"
            })
            .Build();

    private static DbContextOptions<AppDbContext> CreateRetryingOptions()
    {
        var connectionString = Environment.GetEnvironmentVariable(TestConnectionVariable);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"{TestConnectionVariable} is unset; SQL integration tests require the isolated local test database.");
        }

        var validated = SqlServerTestConnectionStringValidator.Validate(connectionString);
        return new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(validated.ConnectionString, sqlOptions =>
                sqlOptions.EnableRetryOnFailure(5, TimeSpan.FromSeconds(2), null))
            .Options;
    }

    private static async Task VerifyRequiredSchemaAsync(DbContextOptions<AppDbContext> options)
    {
        await using var context = new AppDbContext(options);
        await SqlServerRefreshTokenSchemaVerifier.VerifyAsync(context);
    }

    private static async Task DeleteUserByEmailAsync(
        DbContextOptions<AppDbContext> options,
        string email)
    {
        await using var context = new AppDbContext(options);
        var userId = await context.AppUsers
            .Where(user => user.Email == email)
            .Select(user => (int?)user.Id)
            .SingleOrDefaultAsync();
        if (userId.HasValue)
        {
            await DeleteUserAsync(options, userId.Value);
        }
    }

    private static async Task DeleteUserAsync(DbContextOptions<AppDbContext> options, int userId)
    {
        await using var context = new AppDbContext(options);
        await context.RefreshTokens
            .Where(token => token.UserId == userId)
            .ExecuteDeleteAsync();
        await context.AppUsers
            .Where(user => user.Id == userId)
            .ExecuteDeleteAsync();
    }

    private static HttpContext CreateHttpContext()
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        return context;
    }

    private static ClaimsPrincipal CreateMicrosoftPrincipal() =>
        new(new ClaimsIdentity(
        [
            new Claim("oid", ObjectId),
            new Claim("tid", TenantId)
        ], "test"));

    private static RefreshToken CreateRefreshToken(int userId, string rawToken) =>
        new()
        {
            UserId = userId,
            TokenHash = Hash(rawToken),
            ExpiresAt = DateTime.UtcNow.AddDays(1),
            CreatedAt = DateTime.UtcNow
        };

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}
