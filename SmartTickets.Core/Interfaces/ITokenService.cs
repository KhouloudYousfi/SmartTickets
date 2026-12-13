using SmartTickets.Core.DTOs.Auth;
using SmartTickets.Core.Entities;
using Microsoft.AspNetCore.Http;

namespace SmartTickets.Core.Interfaces;

public interface ITokenService
{
    /// <summary>
    /// Génère un Access Token JWT (15 min)
    /// </summary>
    string GenerateAccessToken(AppUser user);

    /// <summary>
    /// Génère un Refresh Token aléatoire sécurisé
    /// </summary>
    string GenerateRefreshToken();

    /// <summary>
    /// Crée la réponse d'auth complète (Access + Refresh + Cookie)
    /// </summary>
    Task<AuthResponse> GenerateAuthResponseAsync(
        AppUser user,
        HttpResponse httpResponse,
        CancellationToken ct = default);

    string HashRefreshTokenForStorage(string refreshToken);

    Task<PreparedAuthSession> PrepareAuthSessionAsync(
        AppUser user,
        string refreshToken,
        HttpResponse httpResponse,
        CancellationToken ct = default);

    PreparedAuthSession PrepareExistingAuthSession(
        AppUser user,
        string refreshToken,
        DateTime refreshTokenExpiresAt,
        HttpResponse httpResponse);

    Task<AuthResponse> RotateRefreshTokenAsync(
        string refreshToken,
        HttpResponse httpResponse,
        CancellationToken ct = default);

    /// <summary>
    /// Valide un Refresh Token et retourne l'utilisateur associé
    /// </summary>
    Task<(AppUser? User, string? Error)> ValidateRefreshTokenAsync(
        string refreshToken,
        CancellationToken ct = default);

    /// <summary>
    /// Revoke un Refresh Token
    /// </summary>
    Task<bool> TryRevokeRefreshTokenAsync(
        string refreshToken,
        string? replacedByToken = null,
        CancellationToken ct = default);

    /// <summary>
    /// Revoke tous les Refresh Tokens d'un utilisateur
    /// </summary>
    Task RevokeAllUserTokensAsync(
        int userId,
        CancellationToken ct = default);
}
