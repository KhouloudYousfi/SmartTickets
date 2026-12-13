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

namespace SmartTickets.Tests.Auth;

public sealed class LocalEmailVerificationTests
{
    private static DbContextOptions<AppDbContext> InMemoryOptions() =>
        new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

    private static IConfiguration Configuration() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:RestrictedDomain"] = "itanis.tn",
                ["Auth:BCryptWorkFactor"] = "11",
                ["Jwt:SecretKey"] = "test-only-signing-key-with-at-least-32-bytes",
                ["Jwt:Issuer"] = "SmartTicketsApi",
                ["Jwt:Audience"] = "SmartTicketsClient"
            })
            .Build();

    private static ITokenReplayCache CreateReplayCache() =>
        new InMemoryTokenReplayCache(
            new MemoryCache(new MemoryCacheOptions()),
            TimeSpan.FromMinutes(5));

    [Fact]
    public async Task Login_ActiveUnlinkedLocalAccountIsAllowed()
    {
        await using var context = new AppDbContext(InMemoryOptions());
        context.AppUsers.Add(new AppUser
        {
            Email = "unverified@itanis.tn",
            Nom = "User",
            Prenom = "Unverified",
            MotDePasseHash = BCrypt.Net.BCrypt.HashPassword("Password123!", 11),
            AuthProvider = AuthProvider.Local,
            IsEmailVerified = false
        });
        await context.SaveChangesAsync();

        var tokenService = new Mock<ITokenService>();
        tokenService
            .Setup(service => service.GenerateAuthResponseAsync(
                It.IsAny<AppUser>(),
                It.IsAny<HttpResponse>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AuthResponse
            {
                AccessToken = "access-token",
                User = new UserDto(),
                ExpiresAt = DateTime.UtcNow.AddMinutes(15)
            });
        var authService = new AuthService(
            context,
            tokenService.Object,
            Configuration(),
            CreateReplayCache());

        var response = await authService.LoginAsync(new LoginRequest
            {
                Email = "unverified@itanis.tn",
                Password = "Password123!"
            }, new DefaultHttpContext().Response);

        Assert.Equal("access-token", response.AccessToken);
        tokenService.Verify(service => service.GenerateAuthResponseAsync(
            It.IsAny<AppUser>(),
            It.IsAny<HttpResponse>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RefreshToken_ActiveUnlinkedAccountIsAllowed()
    {
        await using var context = new AppDbContext(InMemoryOptions());
        var refreshToken = "test-refresh-token";
        var user = new AppUser
        {
            Email = "unverified@itanis.tn",
            Nom = "User",
            Prenom = "Unverified",
            IsEmailVerified = false
        };
        context.AppUsers.Add(user);
        await context.SaveChangesAsync();

        context.RefreshTokens.Add(new RefreshToken
        {
            UserId = user.Id,
            TokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(refreshToken)))
                .ToLowerInvariant(),
            ExpiresAt = DateTime.UtcNow.AddDays(1)
        });
        await context.SaveChangesAsync();

        var httpContext = new DefaultHttpContext();
        httpContext.Request.Scheme = "https";
        httpContext.Request.Headers.Cookie = $"refreshToken={refreshToken}";
        var tokenService = new TokenService(
            context,
            Configuration(),
            new HttpContextAccessor { HttpContext = httpContext });

        var response = await tokenService.RotateRefreshTokenAsync(
            refreshToken,
            httpContext.Response);

        Assert.NotNull(response.AccessToken);
        Assert.Contains("refreshToken=", httpContext.Response.Headers.SetCookie.ToString());
        Assert.Equal(2, await context.RefreshTokens.CountAsync());
    }

    [Fact]
    public async Task TokenIssuance_ActiveUnlinkedLocalAccountIsAllowed()
    {
        await using var context = new AppDbContext(InMemoryOptions());
        var tokenService = new TokenService(
            context,
            Configuration(),
            new HttpContextAccessor());

        var accessToken = tokenService.GenerateAccessToken(new AppUser
        {
            Id = 1,
            Email = "unverified@itanis.tn",
            Nom = "Unverified",
            Prenom = "Local",
            IsEmailVerified = false,
            AuthProvider = AuthProvider.Local
        });

        Assert.False(string.IsNullOrWhiteSpace(accessToken));
    }
}
