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

namespace SmartTickets.Tests.Auth;

[Collection("JWT environment configuration")]
public sealed class AuthMicrosoftLinkingTests
{
    private const string TenantId = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";
    private const string ObjectId = "11111111-1111-1111-1111-111111111111";

    [Fact]
    public async Task Link_UsesMicrosoftIdentityWithoutEmailEqualityAndPreservesLocalPassword()
    {
        var previousSecret = Environment.GetEnvironmentVariable("SMARTTICKETS_JWT_SECRET");
        try
        {
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_SECRET", null);
            await using var context = CreateContext();
            var passwordHash = BCrypt.Net.BCrypt.HashPassword("Password123!", 10);
            var user = new AppUser
            {
                Email = "local@example.test",
                Nom = "Local",
                Prenom = "User",
                MotDePasseHash = passwordHash,
                AuthProvider = AuthProvider.Local,
                IsActive = true,
                IsEmailVerified = false
            };
            context.AppUsers.Add(user);
            await context.SaveChangesAsync();

            var oldToken = "existing-refresh-token";
            context.RefreshTokens.Add(new RefreshToken
            {
                UserId = user.Id,
                TokenHash = Hash(oldToken),
                ExpiresAt = DateTime.UtcNow.AddDays(1)
            });
            await context.SaveChangesAsync();

            var httpContext = new DefaultHttpContext();
            httpContext.Request.Scheme = "https";
            var tokenService = CreateTokenService(context, httpContext);
            var service = CreateAuthService(context, tokenService, Principal(
                ObjectId,
                TenantId,
                "microsoft@example.test"));

            var response = await service.LinkMicrosoftAccountAsync(
                user.Id,
                new LinkMicrosoftRequest
                {
                    CurrentPassword = "Password123!",
                    IdToken = "validated-test-token"
                },
                httpContext.Response);

            var linkedUser = await context.AppUsers.SingleAsync(account => account.Id == user.Id);
            Assert.Equal(ObjectId, linkedUser.MicrosoftId);
            Assert.Equal(TenantId, linkedUser.MicrosoftTenantId);
            Assert.True(linkedUser.IsEmailVerified);
            Assert.Equal(passwordHash, linkedUser.MotDePasseHash);
            Assert.True(BCrypt.Net.BCrypt.Verify("Password123!", linkedUser.MotDePasseHash));
            Assert.True((await context.RefreshTokens.SingleAsync(token => token.TokenHash == Hash(oldToken))).IsRevoked);
            Assert.Equal(2, await context.RefreshTokens.CountAsync());
            Assert.Contains("refreshToken=", httpContext.Response.Headers.SetCookie.ToString());
            Assert.True(response.User.IsEmailVerified);
        }
        finally
        {
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_SECRET", previousSecret);
        }
    }

    [Fact]
    public async Task Link_AlreadyLinkedIdentityReturnsConflictWithoutReplacingIt()
    {
        await using var context = CreateContext();
        var user = CreateUser("local@example.test");
        user.MicrosoftId = ObjectId;
        user.MicrosoftTenantId = TenantId;
        user.IsEmailVerified = true;
        context.AppUsers.Add(user);
        await context.SaveChangesAsync();

        var httpContext = new DefaultHttpContext();
        var service = CreateAuthService(
            context,
            CreateTokenService(context, httpContext),
            Principal(ObjectId, TenantId, "different@example.test"));

        await Assert.ThrowsAsync<MicrosoftAccountLinkConflictException>(() =>
            service.LinkMicrosoftAccountAsync(
                user.Id,
                new LinkMicrosoftRequest
                {
                    CurrentPassword = "Password123!",
                    IdToken = "validated-test-token"
                },
                httpContext.Response));

        var persisted = await context.AppUsers.SingleAsync(account => account.Id == user.Id);
        Assert.Equal(ObjectId, persisted.MicrosoftId);
        Assert.Empty(await context.RefreshTokens.ToListAsync());
        Assert.False(httpContext.Response.Headers.ContainsKey("Set-Cookie"));
    }

    [Fact]
    public async Task Link_IdentityAlreadyUsedByAnotherAccountReturnsConflict()
    {
        await using var context = CreateContext();
        var linkingUser = CreateUser("local@example.test");
        var existingUser = CreateUser("other@example.test");
        existingUser.MicrosoftId = ObjectId;
        existingUser.MicrosoftTenantId = TenantId;
        existingUser.IsEmailVerified = true;
        context.AppUsers.AddRange(linkingUser, existingUser);
        await context.SaveChangesAsync();

        var httpContext = new DefaultHttpContext();
        var service = CreateAuthService(
            context,
            CreateTokenService(context, httpContext),
            Principal(ObjectId, TenantId));

        await Assert.ThrowsAsync<MicrosoftAccountLinkConflictException>(() =>
            service.LinkMicrosoftAccountAsync(
                linkingUser.Id,
                new LinkMicrosoftRequest
                {
                    CurrentPassword = "Password123!",
                    IdToken = "validated-test-token"
                },
                httpContext.Response));

        Assert.Null((await context.AppUsers.SingleAsync(account => account.Id == linkingUser.Id)).MicrosoftId);
        Assert.False(httpContext.Response.Headers.ContainsKey("Set-Cookie"));
    }

    [Fact]
    public async Task LegacyMicrosoftLink_IsReportedAsLinkedEvenWhenStoredFlagIsFalse()
    {
        await using var context = CreateContext();
        var user = CreateUser("local@example.test");
        user.MicrosoftId = ObjectId;
        user.MicrosoftTenantId = TenantId;
        user.IsEmailVerified = false;
        context.AppUsers.Add(user);
        await context.SaveChangesAsync();

        var httpContext = new DefaultHttpContext();
        httpContext.Request.Scheme = "https";
        var tokenService = CreateTokenService(context, httpContext);
        var authService = CreateAuthService(
            context,
            tokenService,
            Principal(ObjectId, TenantId));

        var authResponse = await tokenService.GenerateAuthResponseAsync(user, httpContext.Response);
        var currentUser = await authService.GetCurrentUserAsync(new ClaimsPrincipal(
            new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, user.Id.ToString())],
                "test")));

        Assert.True(authResponse.User.IsEmailVerified);
        Assert.True(currentUser?.IsEmailVerified);
    }

    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static AppUser CreateUser(string email) =>
        new()
        {
            Email = email,
            Nom = "Test",
            Prenom = "User",
            MotDePasseHash = BCrypt.Net.BCrypt.HashPassword("Password123!", 10),
            AuthProvider = AuthProvider.Local,
            IsActive = true,
            IsEmailVerified = false
        };

    private static IConfiguration Configuration() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:BCryptWorkFactor"] = "4",
                ["AzureAd:Enabled"] = "true",
                ["AzureAd:ClientId"] = "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb",
                ["AzureAd:TenantId"] = TenantId,
                ["Jwt:SecretKey"] = "test-only-signing-key-with-at-least-32-bytes",
                ["Jwt:Issuer"] = "SmartTicketsApi",
                ["Jwt:Audience"] = "SmartTicketsClient"
            })
            .Build();

    private static TokenService CreateTokenService(AppDbContext context, HttpContext httpContext) =>
        new(context, Configuration(), new HttpContextAccessor { HttpContext = httpContext });

    private static AuthService CreateAuthService(
        AppDbContext context,
        TokenService tokenService,
        ClaimsPrincipal principal) =>
        new(
            context,
            tokenService,
            Configuration(),
            null,
            (_, _) => Task.FromResult(principal));

    private static ClaimsPrincipal Principal(string objectId, string tenantId, string? email = null)
    {
        var claims = new List<Claim>
        {
            new("oid", objectId),
            new("tid", tenantId)
        };
        if (email != null)
        {
            claims.Add(new Claim("email", email));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }

    private static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
}
