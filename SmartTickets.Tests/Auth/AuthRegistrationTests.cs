using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moq;
using SmartTickets.Core.DTOs.Auth;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Core.Exceptions;
using SmartTickets.Core.Interfaces;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.Services;

namespace SmartTickets.Tests.Auth;

[Collection("JWT environment configuration")]
public sealed class AuthRegistrationTests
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
                ["Auth:BCryptWorkFactor"] = "10",
                ["Jwt:SecretKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)),
                ["Jwt:Issuer"] = "SmartTicketsTestIssuer",
                ["Jwt:Audience"] = "SmartTicketsTestAudience",
                ["Jwt:AccessTokenExpirationMinutes"] = "15",
                ["Jwt:RefreshTokenExpirationDays"] = "7"
            })
            .Build();

    [Fact]
    public async Task RegisterAsync_CreatesLocalAccountAndStartsSession()
    {
        var previousSecret = Environment.GetEnvironmentVariable("SMARTTICKETS_JWT_SECRET");
        var previousIssuer = Environment.GetEnvironmentVariable("SMARTTICKETS_JWT_ISSUER");
        var previousAudience = Environment.GetEnvironmentVariable("SMARTTICKETS_JWT_AUDIENCE");

        try
        {
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_SECRET", null);
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_ISSUER", null);
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_AUDIENCE", null);

            await using var context = new AppDbContext(InMemoryOptions());
            var configuration = Configuration();
            var httpContext = new DefaultHttpContext();
            httpContext.Request.Scheme = "https";
            var httpContextAccessor = new HttpContextAccessor { HttpContext = httpContext };
            var tokenService = new TokenService(context, configuration, httpContextAccessor);
            var authService = new AuthService(context, tokenService, configuration);

            var response = await authService.RegisterAsync(
                new RegisterRequest
                {
                    Email = " User@Gmail.com ",
                    Password = "Password123!",
                    Nom = " Test ",
                    Prenom = " User ",
                    TermsAccepted = true
                },
                httpContext.Response);

            var user = Assert.Single(await context.AppUsers.ToListAsync());
            Assert.Equal("user@gmail.com", user.Email);
            Assert.Equal("Test", user.Nom);
            Assert.Equal("User", user.Prenom);
            Assert.Equal(AuthProvider.Local, user.AuthProvider);
            Assert.Null(user.MicrosoftId);
            Assert.Null(user.MicrosoftTenantId);
            Assert.True(user.IsActive);
            Assert.False(user.IsEmailVerified);
            Assert.False(response.User.IsEmailVerified);
            Assert.NotEqual("Password123!", user.MotDePasseHash);
            Assert.True(BCrypt.Net.BCrypt.Verify("Password123!", user.MotDePasseHash));
            Assert.Equal("user@gmail.com", response.User.Email);
            Assert.True(httpContext.Response.Headers.ContainsKey("Set-Cookie"));
            Assert.Single(await context.RefreshTokens.ToListAsync());

            var accessToken = new JwtSecurityTokenHandler().ReadJwtToken(response.AccessToken);
            Assert.Equal("user@gmail.com", accessToken.Claims
                .Single(claim => claim.Type == JwtRegisteredClaimNames.Email).Value);
            Assert.DoesNotContain(accessToken.Claims, claim =>
                claim.Type == ClaimTypes.Role || claim.Type is "role" or "roles");

            var loginContext = new DefaultHttpContext();
            loginContext.Request.Scheme = "https";
            httpContextAccessor.HttpContext = loginContext;
            var loginResponse = await authService.LoginAsync(
                new LoginRequest { Email = "USER@GMAIL.COM", Password = "Password123!" },
                loginContext.Response);

            Assert.Equal(user.Id, loginResponse.User.Id);
            Assert.Equal(2, await context.RefreshTokens.CountAsync());
        }

        finally
        {
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_SECRET", previousSecret);
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_ISSUER", previousIssuer);
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_AUDIENCE", previousAudience);
        }
    }

    [Fact]
    public async Task RegisterAsync_RejectsCaseInsensitiveDuplicateWithoutIssuingTokens()
    {
        await using var context = new AppDbContext(InMemoryOptions());
        context.AppUsers.Add(new AppUser
        {
            Email = "user@gmail.com",
            Nom = "Existing",
            Prenom = "User"
        });
        await context.SaveChangesAsync();

        var tokenService = new Mock<ITokenService>();
        var authService = new AuthService(context, tokenService.Object, Configuration());

        await Assert.ThrowsAsync<AccountAlreadyExistsException>(() =>
            authService.RegisterAsync(
                new RegisterRequest
                {
                    Email = "USER@GMAIL.COM",
                    Password = "Password123!",
                    Nom = "New",
                    Prenom = "User",
                    TermsAccepted = true
                },
                new DefaultHttpContext().Response));

        Assert.Single(await context.AppUsers.ToListAsync());
        tokenService.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task RegisterAsync_AppendsCookieOnlyAfterSessionPreparationAndNeverReturnsRefreshToken()
    {
        await using var context = new AppDbContext(InMemoryOptions());
        var httpContext = new DefaultHttpContext();
        var tokenService = new Mock<ITokenService>();
        const string refreshToken = "sensitive-refresh-token";
        var cookieWasAbsentDuringPreparation = false;
        tokenService.Setup(service => service.GenerateRefreshToken()).Returns(refreshToken);
        tokenService.Setup(service => service.HashRefreshTokenForStorage(refreshToken)).Returns("refresh-hash");
        tokenService
            .Setup(service => service.PrepareAuthSessionAsync(
                It.IsAny<AppUser>(),
                refreshToken,
                It.IsAny<HttpResponse>(),
                It.IsAny<CancellationToken>()))
            .Callback<AppUser, string, HttpResponse, CancellationToken>((_, _, response, _) =>
                cookieWasAbsentDuringPreparation = !response.Headers.ContainsKey("Set-Cookie"))
            .ReturnsAsync(new PreparedAuthSession(
                new AuthResponse
                {
                    AccessToken = "access-token",
                    User = new UserDto { Email = "user@example.test" },
                    ExpiresAt = DateTime.UtcNow.AddMinutes(15)
                },
                () => httpContext.Response.Cookies.Append("refreshToken", refreshToken)));
        var service = new AuthService(context, tokenService.Object, Configuration());

        var response = await service.RegisterAsync(
            new RegisterRequest
            {
                Email = "user@example.test",
                Password = "Password123!",
                Nom = "User",
                Prenom = "Test",
                TermsAccepted = true
            },
            httpContext.Response);

        Assert.True(cookieWasAbsentDuringPreparation);
        Assert.True(httpContext.Response.Headers.ContainsKey("Set-Cookie"));
        Assert.DoesNotContain(refreshToken, JsonSerializer.Serialize(response));
    }

    [Fact]
    public async Task RegisterAsync_RejectsPasswordOutsideBcryptPolicy()
    {
        await using var context = new AppDbContext(InMemoryOptions());
        var tokenService = new Mock<ITokenService>();
        var authService = new AuthService(context, tokenService.Object, Configuration());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            authService.RegisterAsync(
                new RegisterRequest
                {
                    Email = "user@gmail.com",
                    Password = new string('a', 73),
                    Nom = "User",
                    Prenom = "Test",
                    TermsAccepted = true
                },
                new DefaultHttpContext().Response));

        Assert.Empty(await context.AppUsers.ToListAsync());
        tokenService.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task RegisterAsync_RejectsMissingTermsAcceptanceBeforeIssuingTokens()
    {
        await using var context = new AppDbContext(InMemoryOptions());
        var tokenService = new Mock<ITokenService>();
        var authService = new AuthService(context, tokenService.Object, Configuration());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            authService.RegisterAsync(
                new RegisterRequest
                {
                    Email = "user@example.test",
                    Password = "Password123!",
                    Nom = "User",
                    Prenom = "Test"
                },
                new DefaultHttpContext().Response));

        Assert.Empty(await context.AppUsers.ToListAsync());
        tokenService.VerifyNoOtherCalls();
    }
}
