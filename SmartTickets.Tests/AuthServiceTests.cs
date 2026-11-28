using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using Moq;
using SmartTickets.Core.DTOs.Auth;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Core.Interfaces;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.Services;
using Xunit;

namespace SmartTickets.Tests;

[Collection("JWT environment configuration")]
public class AuthServiceTests
{
    private static DbContextOptions<AppDbContext> InMemoryOptions() =>
        new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

    private static IConfiguration MockConfig(
        string domain = "example.test",
        string workFactor = "4") =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:RestrictedDomain"] = domain,
                ["Auth:BCryptWorkFactor"]  = workFactor
            })
            .Build();

    private static AuthService BuildService(AppDbContext ctx, ITokenService? tokenService = null)
    {
        var tokenSvc = tokenService ?? new Mock<ITokenService>().Object;
        var replayCache = new InMemoryTokenReplayCache(
            new MemoryCache(new MemoryCacheOptions()),
            TimeSpan.FromMinutes(5));
        return new AuthService(ctx, tokenSvc, MockConfig(), replayCache);
    }

    [Fact]
    public void GenerateAccessToken_UnverifiedLocalAccountIsRejected()
    {
        using var ctx = new AppDbContext(InMemoryOptions());
        var tokenService = new TokenService(
            ctx,
            new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Jwt:SecretKey"] = "test-only-signing-key-with-at-least-32-bytes"
                })
                .Build(),
            new HttpContextAccessor());

        Assert.Throws<UnauthorizedAccessException>(() => tokenService.GenerateAccessToken(new AppUser
        {
            Id = 43,
            Email = "ordinary.user@example.test",
            Nom = "Ordinary",
            Prenom = "User",
            IsEmailVerified = false,
            AuthProvider = AuthProvider.Local
        }));
    }

    [Fact]
    public void GenerateAccessToken_InactiveAccountIsRejected()
    {
        using var ctx = new AppDbContext(InMemoryOptions());
        var tokenService = new TokenService(
            ctx,
            new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Jwt:SecretKey"] = "test-only-signing-key-with-at-least-32-bytes",
                    ["Jwt:Issuer"] = "SmartTicketsApi",
                    ["Jwt:Audience"] = "SmartTicketsClient",
                    ["Jwt:AccessTokenExpirationMinutes"] = "60"
                })
                .Build(),
            new HttpContextAccessor());

        Assert.Throws<UnauthorizedAccessException>(() => tokenService.GenerateAccessToken(new AppUser
        {
            Id = 42,
            Email = "inactive@example.test",
            Nom = "User",
            Prenom = "Inactive",
            IsEmailVerified = true,
            IsActive = false,
            AuthProvider = AuthProvider.Local
        }));
    }

    [Fact]
    public void GenerateAccessToken_WithoutConfiguredSigningKey_Throws()
    {
        var previousSecret = Environment.GetEnvironmentVariable("SMARTTICKETS_JWT_SECRET");
        try
        {
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_SECRET", null);
            using var ctx = new AppDbContext(InMemoryOptions());
            var tokenService = new TokenService(
                ctx,
                new ConfigurationBuilder().Build(),
                new HttpContextAccessor());

            Assert.Throws<InvalidOperationException>(() => tokenService.GenerateAccessToken(new AppUser
            {
                Id = 42,
                Email = "user@example.test",
                Nom = "User",
                Prenom = "Test",
                IsEmailVerified = true,
                AuthProvider = AuthProvider.Local
            }));
        }
        finally
        {
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_SECRET", previousSecret);
        }
    }

    [Fact]
    public async Task Login_MixedCaseEmail_Succeeds()
    {
        using var ctx = new AppDbContext(InMemoryOptions());
        var passwordHash = BCrypt.Net.BCrypt.HashPassword("Password123!", 11);
        var user = new AppUser
        {
            Email = "admin@example.test",
            Nom = "User",
            Prenom = "System",
            AuthProvider = AuthProvider.Local,
            MotDePasseHash = passwordHash,
            IsEmailVerified = true,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        ctx.AppUsers.Add(user);
        await ctx.SaveChangesAsync();

        var tokenMock = new Mock<ITokenService>();
        tokenMock
            .Setup(t => t.GenerateAuthResponseAsync(
                It.IsAny<AppUser>(),
                It.IsAny<HttpResponse>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AuthResponse
            {
                AccessToken = "token",
                User = new UserDto(),
                ExpiresAt = DateTime.UtcNow.AddMinutes(15)
            });

        var svc = BuildService(ctx, tokenMock.Object);
        var req = new LoginRequest
        {
            Email = "Admin@EXAMPLE.TEST",
            Password = "Password123!"
        };

        var response = await svc.LoginAsync(req, new Mock<HttpResponse>().Object);

        Assert.NotNull(response);
        Assert.Equal("token", response.AccessToken);
    }

    [Fact]
    public async Task Login_WithRealTokenServiceIssuesValidJwtAndRefreshCookie()
    {
        var signingSecret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        const string issuer = "SmartTicketsTestIssuer";
        const string audience = "SmartTicketsTestAudience";
        var previousSecret = Environment.GetEnvironmentVariable("SMARTTICKETS_JWT_SECRET");
        var previousIssuer = Environment.GetEnvironmentVariable("SMARTTICKETS_JWT_ISSUER");
        var previousAudience = Environment.GetEnvironmentVariable("SMARTTICKETS_JWT_AUDIENCE");

        try
        {
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_SECRET", null);
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_ISSUER", null);
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_AUDIENCE", null);

            using var ctx = new AppDbContext(InMemoryOptions());
            var user = new AppUser
            {
                Email = "login@example.test",
                Nom = "User",
                Prenom = "Login",
                AuthProvider = AuthProvider.Local,
                MotDePasseHash = BCrypt.Net.BCrypt.HashPassword("Password123!", 10),
                IsEmailVerified = true,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            ctx.AppUsers.Add(user);
            await ctx.SaveChangesAsync();

            var httpContext = new DefaultHttpContext();
            httpContext.Request.Scheme = "https";
            var jwtConfiguration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Jwt:SecretKey"] = signingSecret,
                    ["Jwt:Issuer"] = issuer,
                    ["Jwt:Audience"] = audience,
                    ["Jwt:AccessTokenExpirationMinutes"] = "15",
                    ["Jwt:RefreshTokenExpirationDays"] = "7"
                })
                .Build();
            var tokenService = new TokenService(
                ctx,
                jwtConfiguration,
                new HttpContextAccessor { HttpContext = httpContext });
            var authService = BuildService(ctx, tokenService);

            var response = await authService.LoginAsync(
                new LoginRequest { Email = user.Email, Password = "Password123!" },
                httpContext.Response);

            Assert.False(string.IsNullOrWhiteSpace(response.AccessToken));
            new JwtSecurityTokenHandler().ValidateToken(
                response.AccessToken,
                new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = issuer,
                    ValidateAudience = true,
                    ValidAudience = audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingSecret)),
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.Zero
                },
                out _);
            Assert.Contains(
                "refreshToken=",
                httpContext.Response.Headers.SetCookie.ToString(),
                StringComparison.OrdinalIgnoreCase);
            Assert.Single(ctx.RefreshTokens);
        }
        finally
        {
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_SECRET", previousSecret);
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_ISSUER", previousIssuer);
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_AUDIENCE", previousAudience);
        }
    }

    [Fact]
    public async Task Login_InvalidCredentials_ThrowsUnauthorizedAccessException()
    {
        using var ctx = new AppDbContext(InMemoryOptions());
        var svc = BuildService(ctx);

        var exception = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            svc.LoginAsync(new LoginRequest
            {
                Email = "missing@example.test",
                Password = "wrong-password"
            }, new Mock<HttpResponse>().Object));

        Assert.Equal("Email ou mot de passe incorrect.", exception.Message);
    }

    [Fact]
    public async Task Login_LegacyPlainTextPasswordIsRejectedWithoutMutation()
    {
        using var ctx = new AppDbContext(InMemoryOptions());
        var user = new AppUser
        {
            Email = "legacy@example.test",
            Nom = "Legacy",
            Prenom = "User",
            AuthProvider = AuthProvider.Local,
            MotDePasseHash = "Password123!",
            IsEmailVerified = true,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        ctx.AppUsers.Add(user);
        await ctx.SaveChangesAsync();

        var tokenMock = new Mock<ITokenService>();
        var svc = BuildService(ctx, tokenMock.Object);
        var req = new LoginRequest
        {
            Email = "Legacy@EXAMPLE.TEST ",
            Password = "Password123!"
        };

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            svc.LoginAsync(req, new Mock<HttpResponse>().Object));

        Assert.Equal("Password123!", user.MotDePasseHash);
        tokenMock.Verify(tokenService => tokenService.GenerateAuthResponseAsync(
            It.IsAny<AppUser>(),
            It.IsAny<HttpResponse>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }
}
