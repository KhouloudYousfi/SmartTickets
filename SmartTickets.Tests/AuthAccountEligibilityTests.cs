using System.Security.Claims;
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
        var user = CreateUser("user@itanis.tn", isActive: false, isEmailVerified: true);
        context.AppUsers.Add(user);
        await context.SaveChangesAsync();

        var isEligible = await AccountAccessTokenValidation.IsAccountEligibleAsync(
            context,
            user.Id,
            CancellationToken.None);

        Assert.False(isEligible);
    }

    [Fact]
    public async Task AccessTokenValidation_AcceptsActiveUnlinkedLocalAccount()
    {
        await using var context = CreateContext();
        var user = CreateUser("user@itanis.tn", isActive: true, isEmailVerified: false);
        context.AppUsers.Add(user);
        await context.SaveChangesAsync();

        var isEligible = await AccountAccessTokenValidation.IsAccountEligibleAsync(
            context,
            user.Id,
            CancellationToken.None);

        Assert.True(isEligible);
    }

    [Fact]
    public async Task AccessTokenValidation_AcceptsEligibleActiveAccount()
    {
        await using var context = CreateContext();
        var user = CreateUser("user@itanis.tn", isActive: true, isEmailVerified: true);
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
        var user = CreateUser("user@itanis.tn", isActive: true, isEmailVerified: true);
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
            "user@itanis.tn",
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
                new LoginRequest { Email = "user@itanis.tn", Password = "Password123!" },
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
                CreateUser("user@itanis.tn", isActive: false, isEmailVerified: false),
                new DefaultHttpContext().Response));

        Assert.Empty(await context.RefreshTokens.ToListAsync());
    }

    [Fact]
    public async Task LoginAsync_AcceptsActiveLocalAccountWhenEmailVerificationIsFalse()
    {
        await using var context = CreateContext();
        context.AppUsers.Add(CreateUser(
            "local@itanis.tn",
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

        var response = await service.LoginAsync(
            new LoginRequest { Email = "LOCAL@ITANIS.TN", Password = "Password123!" },
            new DefaultHttpContext().Response);

        Assert.Equal("token", response.AccessToken);
        tokenService.Verify(service => service.GenerateAuthResponseAsync(
            It.IsAny<AppUser>(),
            It.IsAny<HttpResponse>(),
            It.IsAny<CancellationToken>()), Times.Once);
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
            service.FindLinkedMicrosoftAccountAsync(
                "11111111-1111-1111-1111-111111111111",
                "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"));

        Assert.Empty(await context.AppUsers.ToListAsync());
    }

    [Fact]
    public async Task MicrosoftIdentityLookup_RejectsInactiveLinkedAccount()
    {
        await using var context = CreateContext();
        var user = CreateUser("user@itanis.tn", isActive: false, isEmailVerified: true);
        user.MicrosoftId = "11111111-1111-1111-1111-111111111111";
        user.MicrosoftTenantId = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";
        context.AppUsers.Add(user);
        await context.SaveChangesAsync();

        var service = new AuthService(
            context,
            new Mock<ITokenService>().Object,
            Configuration());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.FindLinkedMicrosoftAccountAsync(
                user.MicrosoftId,
                user.MicrosoftTenantId));

        Assert.Single(await context.AppUsers.ToListAsync());
    }

    [Fact]
    public async Task MicrosoftIdentityLookup_AcceptsActiveLinkedIdentityWithoutEmailMatching()
    {
        await using var context = CreateContext();
        var user = CreateUser("user@itanis.tn", isActive: true, isEmailVerified: true);
        user.Email = "different-local-address@itanis.tn";
        user.MicrosoftId = "11111111-1111-1111-1111-111111111111";
        user.MicrosoftTenantId = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";
        context.AppUsers.Add(user);
        await context.SaveChangesAsync();

        var service = new AuthService(
            context,
            new Mock<ITokenService>().Object,
            Configuration());

        var found = await service.FindLinkedMicrosoftAccountAsync(
            user.MicrosoftId,
            user.MicrosoftTenantId);

        Assert.Same(user, found);
    }

    [Fact]
    public async Task MicrosoftIdentityLookup_AcceptsActiveLinkedAccountWhenEmailVerificationIsFalse()
    {
        await using var context = CreateContext();
        var user = CreateUser("user@itanis.tn", isActive: true, isEmailVerified: false);
        user.MicrosoftId = "11111111-1111-1111-1111-111111111111";
        user.MicrosoftTenantId = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";
        context.AppUsers.Add(user);
        await context.SaveChangesAsync();

        var service = new AuthService(
            context,
            new Mock<ITokenService>().Object,
            Configuration());

        var found = await service.FindLinkedMicrosoftAccountAsync(
            user.MicrosoftId,
            user.MicrosoftTenantId);

        Assert.Same(user, found);
    }

    [Fact]
    public async Task MicrosoftLogin_UsesTenantAndObjectIdWithoutAnEmailClaim()
    {
        await using var context = CreateContext();
        const string objectId = "11111111-1111-1111-1111-111111111111";
        const string tenantId = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";
        var user = CreateUser("local-address@example.test", isActive: true, isEmailVerified: false);
        user.MicrosoftId = objectId;
        user.MicrosoftTenantId = tenantId;
        context.AppUsers.Add(user);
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
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:RestrictedDomain"] = "different-domain.example",
                ["AzureAd:Enabled"] = "true",
                ["AzureAd:ClientId"] = "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb",
                ["AzureAd:TenantId"] = tenantId
            })
            .Build();
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("oid", objectId),
            new Claim("tid", tenantId)
        ], "test"));
        var service = new AuthService(
            context,
            tokenService.Object,
            configuration,
            null,
            (_, _) => Task.FromResult(principal));

        var response = await service.MicrosoftLoginAsync(
            new MicrosoftLoginRequest { IdToken = "validated-test-token" },
            new DefaultHttpContext().Response);

        Assert.Equal("token", response.AccessToken);
        tokenService.Verify(service => service.GenerateAuthResponseAsync(
            It.Is<AppUser>(account => account.Id == user.Id),
            It.IsAny<HttpResponse>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task MicrosoftIdentityLookup_RejectsMatchingObjectIdFromDifferentTenant()
    {
        await using var context = CreateContext();
        var user = CreateUser("user@itanis.tn", isActive: true, isEmailVerified: true);
        user.MicrosoftId = "11111111-1111-1111-1111-111111111111";
        user.MicrosoftTenantId = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";
        context.AppUsers.Add(user);
        await context.SaveChangesAsync();
        var service = new AuthService(
            context,
            new Mock<ITokenService>().Object,
            Configuration());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.FindLinkedMicrosoftAccountAsync(
                user.MicrosoftId,
                "cccccccc-cccc-cccc-cccc-cccccccccccc"));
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
                ["Auth:RestrictedDomain"] = "itanis.tn",
                ["Jwt:SecretKey"] = "test-only-signing-key-with-at-least-32-bytes",
                ["Jwt:Issuer"] = "SmartTicketsApi",
                ["Jwt:Audience"] = "SmartTicketsClient"
            })
            .Build();
}
