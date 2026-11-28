using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moq;
using SmartTickets.Core.DTOs.Auth;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Core.Interfaces;
using SmartTickets.Api.Configuration;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.Services;

namespace SmartTickets.Tests;

public sealed class AuthAccountEligibilityTests
{
    [Fact]
    public async Task AccessTokenValidation_RejectsAccountDeactivatedAfterTokenIssuance()
    {
        await using var context = CreateContext();
        var user = CreateUser("user@example.test", isActive: false, isEmailVerified: true);
        context.AppUsers.Add(user);
        await context.SaveChangesAsync();

        var isEligible = await AccountAccessTokenValidation.IsAccountEligibleAsync(
            context,
            user.Id,
            CancellationToken.None);

        Assert.False(isEligible);
    }

    [Fact]
    public async Task AccessTokenValidation_RejectsUnverifiedLocalAccount()
    {
        await using var context = CreateContext();
        var user = CreateUser("user@example.test", isActive: true, isEmailVerified: false);
        context.AppUsers.Add(user);
        await context.SaveChangesAsync();

        var isEligible = await AccountAccessTokenValidation.IsAccountEligibleAsync(
            context,
            user.Id,
            CancellationToken.None);

        Assert.False(isEligible);
    }

    [Fact]
    public async Task AccessTokenValidation_AcceptsEligibleActiveAccount()
    {
        await using var context = CreateContext();
        var user = CreateUser("user@example.test", isActive: true, isEmailVerified: true);
        context.AppUsers.Add(user);
        await context.SaveChangesAsync();

        var isEligible = await AccountAccessTokenValidation.IsAccountEligibleAsync(
            context,
            user.Id,
            CancellationToken.None);

        Assert.True(isEligible);
    }

    [Fact]
    public async Task AccessTokenValidation_PropagatesRequestCancellation()
    {
        await using var context = CreateContext();
        var user = CreateUser("user@example.test", isActive: true, isEmailVerified: true);
        context.AppUsers.Add(user);
        await context.SaveChangesAsync();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            AccountAccessTokenValidation.IsAccountEligibleAsync(context, user.Id, cancellation.Token));
    }

    [Fact]
    public async Task LoginAsync_RejectsInactiveAccount()
    {
        await using var context = CreateContext();
        context.AppUsers.Add(CreateUser(
            "user@example.test",
            isActive: false,
            isEmailVerified: false));
        await context.SaveChangesAsync();

        var tokenService = new Mock<ITokenService>();
        var service = new AuthService(
            context,
            tokenService.Object,
            Configuration());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.LoginAsync(
                new LoginRequest { Email = "user@example.test", Password = "Password123!" },
                new DefaultHttpContext().Response));

        tokenService.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GenerateAuthResponseAsync_RejectsInactiveAccountsBeforeIssuance()
    {
        await using var context = CreateContext();
        var tokenService = CreateTokenService(context);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            tokenService.GenerateAuthResponseAsync(
                CreateUser("user@example.test", isActive: false, isEmailVerified: false),
                new DefaultHttpContext().Response));

        Assert.Empty(await context.RefreshTokens.ToListAsync());
    }

    [Fact]
    public async Task LoginAsync_RejectsActiveLocalAccountWhenEmailVerificationIsFalse()
    {
        await using var context = CreateContext();
        context.AppUsers.Add(CreateUser(
            "local@example.test",
            isActive: true,
            isEmailVerified: false));
        await context.SaveChangesAsync();

        var tokenService = new Mock<ITokenService>();
        tokenService
            .Setup(service => service.GenerateAuthResponseAsync(
                It.IsAny<AppUser>(),
                It.IsAny<HttpResponse>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AuthResponse
            {
                AccessToken = "token",
                User = new UserDto(),
                ExpiresAt = DateTime.UtcNow.AddMinutes(15)
            });
        var service = new AuthService(
            context,
            tokenService.Object,
            Configuration());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.LoginAsync(
                new LoginRequest { Email = "LOCAL@EXAMPLE.TEST", Password = "Password123!" },
                new DefaultHttpContext().Response));

        tokenService.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task MicrosoftLogin_WhenDisabled_ReturnsNotSupportedWithoutValidatingAnIdToken()
    {
        await using var context = CreateContext();
        var service = new AuthService(
            context,
            new Mock<ITokenService>().Object,
            Configuration());

        await Assert.ThrowsAsync<NotSupportedException>(() => service.MicrosoftLoginAsync(
            new MicrosoftLoginRequest { IdToken = "not-a-token" },
            new DefaultHttpContext().Response));

        Assert.Empty(await context.AppUsers.ToListAsync());
    }

    [Fact]
    public async Task MicrosoftIdentityLookup_RejectsUnknownAccountWithoutAutoProvisioning()
    {
        await using var context = CreateContext();
        var service = new AuthService(
            context,
            new Mock<ITokenService>().Object,
            Configuration());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.FindProvisionedMicrosoftAccountAsync("unknown-object-id", "user@example.test"));

        Assert.Empty(await context.AppUsers.ToListAsync());
    }

    [Fact]
    public async Task MicrosoftIdentityLookup_RejectsInactiveLinkedAccount()
    {
        await using var context = CreateContext();
        var user = CreateUser("user@example.test", isActive: false, isEmailVerified: true);
        user.MicrosoftId = "linked-object-id";
        context.AppUsers.Add(user);
        await context.SaveChangesAsync();

        var service = new AuthService(
            context,
            new Mock<ITokenService>().Object,
            Configuration());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.FindProvisionedMicrosoftAccountAsync("linked-object-id", user.Email));

        Assert.Single(await context.AppUsers.ToListAsync());
    }

    [Fact]
    public async Task MicrosoftIdentityLookup_AcceptsOnlyApprovedLinkedAccountWithMatchingEmail()
    {
        await using var context = CreateContext();
        var user = CreateUser("user@example.test", isActive: true, isEmailVerified: true);
        user.MicrosoftId = "linked-object-id";
        context.AppUsers.Add(user);
        await context.SaveChangesAsync();

        var service = new AuthService(
            context,
            new Mock<ITokenService>().Object,
            Configuration());

        var found = await service.FindProvisionedMicrosoftAccountAsync(
            "linked-object-id",
            "USER@EXAMPLE.TEST");

        Assert.Same(user, found);
    }

    [Fact]
    public async Task MicrosoftIdentityLookup_AcceptsActiveLinkedAccountWhenEmailVerificationIsFalse()
    {
        await using var context = CreateContext();
        var user = CreateUser("user@example.test", isActive: true, isEmailVerified: false);
        user.MicrosoftId = "linked-object-id";
        context.AppUsers.Add(user);
        await context.SaveChangesAsync();

        var service = new AuthService(
            context,
            new Mock<ITokenService>().Object,
            Configuration());

        var found = await service.FindProvisionedMicrosoftAccountAsync(
            "linked-object-id",
            "USER@EXAMPLE.TEST");

        Assert.Same(user, found);
    }


    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static AppUser CreateUser(
        string email,
        bool isActive,
        bool isEmailVerified) =>
        new()
        {
            Email = email,
            Nom = "Test",
            Prenom = "User",
            MotDePasseHash = BCrypt.Net.BCrypt.HashPassword("Password123!", 11),
            AuthProvider = AuthProvider.Local,
            IsActive = isActive,
            IsEmailVerified = isEmailVerified
        };

    private static TokenService CreateTokenService(AppDbContext context) =>
        new(
            context,
            Configuration(),
            new HttpContextAccessor { HttpContext = new DefaultHttpContext() });

    private static IConfiguration Configuration() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:RestrictedDomain"] = "example.test",
                ["Jwt:SecretKey"] = "test-only-signing-key-with-at-least-32-bytes",
                ["Jwt:Issuer"] = "SmartTicketsApi",
                ["Jwt:Audience"] = "SmartTicketsClient"
            })
            .Build();
}
