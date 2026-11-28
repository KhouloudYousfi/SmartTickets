using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Core.Security;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.Services;

namespace SmartTickets.Tests;

public sealed class AccountProvisioningServiceTests
{
    [Fact]
    public async Task ProvisionAsync_CreatesFirstAndAdditionalApprovedBcryptAccounts()
    {
        await using var context = CreateContext();
        var service = CreateService(context);

        var first = await service.ProvisionAsync(
            "First.User@example.test",
            "First",
            "User",
            "Password123!",
            "Password123!",
            personIsAuthorized: true,
            emailWasVerified: true);
        var second = await service.ProvisionAsync(
            "second.user@example.test",
            "Second",
            "User",
            "Password456!",
            "Password456!",
            personIsAuthorized: true,
            emailWasVerified: true);

        Assert.Equal("first.user@example.test", first.Email);
        Assert.Equal(AuthProvider.Local, first.AuthProvider);
        Assert.True(first.IsEmailVerified);
        Assert.True(second.IsEmailVerified);
        Assert.True(AccountAccessPolicy.CanAuthenticate(first));
        Assert.True(BCrypt.Net.BCrypt.Verify("Password123!", first.MotDePasseHash));
        Assert.True(AccountAccessPolicy.CanAuthenticate(second));
        Assert.True(BCrypt.Net.BCrypt.Verify("Password456!", second.MotDePasseHash));
        Assert.Equal(2, await context.AppUsers.CountAsync());
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task ProvisionAsync_RequiresBothOperatorConfirmations(
        bool personIsAuthorized,
        bool emailWasVerified)
    {
        await using var context = CreateContext();
        var service = CreateService(context);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ProvisionAsync(
            "user@example.test",
            "User",
            "Test",
            "Password123!",
            "Password123!",
            personIsAuthorized,
            emailWasVerified));

        Assert.Empty(await context.AppUsers.ToListAsync());
    }

    [Fact]
    public async Task ProvisionAsync_RejectsDomainOutsideConfiguredRestriction()
    {
        await using var context = CreateContext();
        var service = CreateService(context);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ProvisionAsync(
            "user@example.invalid",
            "User",
            "Test",
            "Password123!",
            "Password123!",
            personIsAuthorized: true,
            emailWasVerified: true));

        Assert.Empty(await context.AppUsers.ToListAsync());
    }

    [Fact]
    public async Task ProvisionAsync_RejectsDuplicateEmailWithoutChangingExistingAccount()
    {
        await using var context = CreateContext();
        var service = CreateService(context);
        var existing = await service.ProvisionAsync(
            "user@example.test",
            "Original",
            "User",
            "OriginalPassword123!",
            "OriginalPassword123!",
            personIsAuthorized: true,
            emailWasVerified: true);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ProvisionAsync(
            "USER@EXAMPLE.TEST",
            "Changed",
            "Attempt",
            "NewPassword123!",
            "NewPassword123!",
            personIsAuthorized: true,
            emailWasVerified: true));

        Assert.Equal("Original", existing.Nom);
        Assert.True(BCrypt.Net.BCrypt.Verify("OriginalPassword123!", existing.MotDePasseHash));
        Assert.Single(await context.AppUsers.ToListAsync());
    }

    [Fact]
    public async Task ApprovePendingAsync_ReplacesUntrustedPasswordOnlyAfterExplicitApproval()
    {
        await using var context = CreateContext();
        var pending = new AppUser
        {
            Email = "pending@example.test",
            Nom = "Pending",
            Prenom = "User",
            MotDePasseHash = "untrusted-registration-password",
            AuthProvider = AuthProvider.Local,
            IsActive = false,
            IsEmailVerified = false
        };
        context.AppUsers.Add(pending);
        var existingRefreshToken = new RefreshToken
        {
            User = pending,
            TokenHash = new string('a', 64),
            ExpiresAt = DateTime.UtcNow.AddDays(1)
        };
        context.RefreshTokens.Add(existingRefreshToken);
        await context.SaveChangesAsync();

        var service = CreateService(context);
        var listedPending = Assert.Single(await service.ListPendingAsync());
        Assert.Equal(pending.Email, listedPending.Email);
        Assert.False(pending.IsActive);
        Assert.False(pending.IsEmailVerified);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApprovePendingAsync(
            pending.Email,
            "Replacement123!",
            "Replacement123!",
            personIsAuthorized: false,
            emailWasVerified: true));

        Assert.False(pending.IsActive);
        Assert.False(pending.IsEmailVerified);
        Assert.Equal("untrusted-registration-password", pending.MotDePasseHash);

        var approved = await service.ApprovePendingAsync(
            pending.Email,
            "Replacement123!",
            "Replacement123!",
            personIsAuthorized: true,
            emailWasVerified: true);

        Assert.True(AccountAccessPolicy.CanAuthenticate(approved));
        Assert.True(approved.IsEmailVerified);
        Assert.True(BCrypt.Net.BCrypt.Verify("Replacement123!", approved.MotDePasseHash));
        Assert.False(BCrypt.Net.BCrypt.Verify("untrusted-registration-password", approved.MotDePasseHash));
        Assert.NotNull(existingRefreshToken.RevokedAt);
    }

    [Fact]
    public async Task ResetPasswordAsync_ReplacesLegacyCredentialWithoutReadingIt()
    {
        await using var context = CreateContext();
        var user = new AppUser
        {
            Email = "legacy@example.test",
            Nom = "Legacy",
            Prenom = "User",
            MotDePasseHash = "legacy-cleartext",
            AuthProvider = AuthProvider.Local,
            IsActive = true,
            IsEmailVerified = true
        };
        context.AppUsers.Add(user);
        var existingRefreshToken = new RefreshToken
        {
            User = user,
            TokenHash = new string('b', 64),
            ExpiresAt = DateTime.UtcNow.AddDays(1)
        };
        context.RefreshTokens.Add(existingRefreshToken);
        await context.SaveChangesAsync();

        await CreateService(context).ResetPasswordAsync(
            user.Email,
            "ResetPassword123!",
            "ResetPassword123!",
            personIsAuthorized: true,
            emailWasVerified: true);

        Assert.True(BCrypt.Net.BCrypt.Verify("ResetPassword123!", user.MotDePasseHash));
        Assert.False(BCrypt.Net.BCrypt.Verify("legacy-cleartext", user.MotDePasseHash));
        Assert.NotNull(existingRefreshToken.RevokedAt);
    }

    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static AccountProvisioningService CreateService(AppDbContext context)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:RestrictedDomain"] = "example.test",
                ["Auth:BCryptWorkFactor"] = "10"
            })
            .Build();
        return new AccountProvisioningService(context, configuration);
    }
}