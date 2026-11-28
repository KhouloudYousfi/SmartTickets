using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Core.Security;
using SmartTickets.Infrastructure.Data;

namespace SmartTickets.Infrastructure.Services;

public sealed record PendingAccount(
    string Email,
    string Nom,
    string Prenom,
    bool IsActive,
    DateTime CreatedAt);

public sealed class AccountProvisioningService
{
    private const int MaximumNameLength = 200;
    private const int MaximumEmailLength = 200;

    private readonly AppDbContext _context;
    private readonly IConfiguration _configuration;

    public AccountProvisioningService(AppDbContext context, IConfiguration configuration)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
    }

    public async Task<AppUser> ProvisionAsync(
        string email,
        string nom,
        string prenom,
        string password,
        string confirmedPassword,
        bool personIsAuthorized,
        bool emailWasVerified,
        CancellationToken cancellationToken = default)
    {
        EnsureOperatorConfirmations(personIsAuthorized, emailWasVerified);
        var normalizedEmail = NormalizeAndValidateEmail(email);
        ValidateIdentityField(nom, nameof(nom));
        ValidateIdentityField(prenom, nameof(prenom));
        ValidatePassword(password, confirmedPassword);

        if (await _context.AppUsers.AnyAsync(
                user => user.Email.ToLower() == normalizedEmail,
                cancellationToken))
        {
            throw new InvalidOperationException("An account with this email already exists.");
        }

        var user = new AppUser
        {
            Email = normalizedEmail,
            Nom = nom.Trim(),
            Prenom = prenom.Trim(),
            MotDePasseHash = LocalPasswordHasher.Hash(password, _configuration),
            AuthProvider = AuthProvider.Local,
            IsActive = true,
            IsEmailVerified = true,
            CreatedAt = DateTime.UtcNow
        };

        _context.AppUsers.Add(user);
        await _context.SaveChangesAsync(cancellationToken);
        return user;
    }

    public async Task<IReadOnlyList<PendingAccount>> ListPendingAsync(
        CancellationToken cancellationToken = default)
    {
        return await _context.AppUsers
            .AsNoTracking()
            .Where(user => !user.IsEmailVerified)
            .OrderBy(user => user.CreatedAt)
            .Select(user => new PendingAccount(
                user.Email,
                user.Nom,
                user.Prenom,
                user.IsActive,
                user.CreatedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<AppUser> ApprovePendingAsync(
        string email,
        string newPassword,
        string confirmedNewPassword,
        bool personIsAuthorized,
        bool emailWasVerified,
        CancellationToken cancellationToken = default)
    {
        EnsureOperatorConfirmations(personIsAuthorized, emailWasVerified);
        var normalizedEmail = NormalizeAndValidateEmail(email);
        ValidatePassword(newPassword, confirmedNewPassword);

        var user = await _context.AppUsers
            .FirstOrDefaultAsync(
                account => account.Email.ToLower() == normalizedEmail,
                cancellationToken);

        if (user is null
            || user.IsEmailVerified
            || user.AuthProvider != AuthProvider.Local
            || !string.IsNullOrWhiteSpace(user.MicrosoftId))
        {
            throw new InvalidOperationException("No eligible pending local account was found.");
        }

        user.MotDePasseHash = LocalPasswordHasher.Hash(newPassword, _configuration);
        user.AuthProvider = AuthProvider.Local;
        user.IsActive = true;
        user.IsEmailVerified = true;
        var now = DateTime.UtcNow;
        user.UpdatedAt = now;
        await RevokeActiveRefreshTokensAsync(user.Id, now, cancellationToken);

        await _context.SaveChangesAsync(cancellationToken);
        return user;
    }

    public async Task<AppUser> ResetPasswordAsync(
        string email,
        string newPassword,
        string confirmedNewPassword,
        bool personIsAuthorized,
        bool emailWasVerified,
        CancellationToken cancellationToken = default)
    {
        EnsureOperatorConfirmations(personIsAuthorized, emailWasVerified);
        var normalizedEmail = NormalizeAndValidateEmail(email);
        ValidatePassword(newPassword, confirmedNewPassword);

        var user = await _context.AppUsers
            .FirstOrDefaultAsync(
                account => account.Email.ToLower() == normalizedEmail,
                cancellationToken);

        if (user is null
            || !AccountAccessPolicy.CanAuthenticate(user)
            || user.AuthProvider != AuthProvider.Local)
        {
            throw new InvalidOperationException("No active, approved local account was found.");
        }

        user.MotDePasseHash = LocalPasswordHasher.Hash(newPassword, _configuration);
        var now = DateTime.UtcNow;
        user.UpdatedAt = now;
        await RevokeActiveRefreshTokensAsync(user.Id, now, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
        return user;
    }

    private async Task RevokeActiveRefreshTokensAsync(
        int userId,
        DateTime revokedAt,
        CancellationToken cancellationToken)
    {
        var activeTokens = await _context.RefreshTokens
            .Where(token => token.UserId == userId
                && token.RevokedAt == null
                && token.ExpiresAt > revokedAt)
            .ToListAsync(cancellationToken);

        foreach (var token in activeTokens)
        {
            token.RevokedAt = revokedAt;
        }
    }

    private string NormalizeAndValidateEmail(string email)
    {
        var normalizedEmail = (email ?? string.Empty).Trim().ToLowerInvariant();
        if (normalizedEmail.Length > MaximumEmailLength
            || !new EmailAddressAttribute().IsValid(normalizedEmail))
        {
            throw new InvalidOperationException("A valid email address is required.");
        }

        ValidateRestrictedDomain(normalizedEmail);
        return normalizedEmail;
    }

    private void ValidateRestrictedDomain(string normalizedEmail)
    {
        var restrictedDomain = _configuration["Auth:RestrictedDomain"]?.Trim();
        if (string.IsNullOrEmpty(restrictedDomain))
        {
            return;
        }

        var emailDomain = normalizedEmail[(normalizedEmail.LastIndexOf('@') + 1)..];
        if (!string.Equals(emailDomain, restrictedDomain, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The email domain is not allowed by local configuration.");
        }
    }

    private static void ValidateIdentityField(string value, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Length > MaximumNameLength)
        {
            throw new InvalidOperationException($"{fieldName} is required and must be at most {MaximumNameLength} characters.");
        }
    }

    private static void ValidatePassword(string password, string confirmedPassword)
    {
        if (!LocalPasswordHasher.IsValidForBcrypt(password))
        {
            throw new InvalidOperationException("The password must contain at least 8 characters and at most 72 UTF-8 bytes.");
        }

        if (!string.Equals(password, confirmedPassword, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Password confirmation does not match.");
        }
    }

    private static void EnsureOperatorConfirmations(bool personIsAuthorized, bool emailWasVerified)
    {
        if (!personIsAuthorized)
        {
            throw new InvalidOperationException("Operator authorization confirmation is required.");
        }

        if (!emailWasVerified)
        {
            throw new InvalidOperationException("Operator email-verification confirmation is required.");
        }
    }
}
