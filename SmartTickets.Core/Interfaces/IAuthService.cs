using SmartTickets.Core.DTOs.Auth;
using Microsoft.AspNetCore.Http;
using System.Security.Claims;

namespace SmartTickets.Core.Interfaces;

public interface IAuthService
{
    Task<AuthResponse> RegisterAsync(
        RegisterRequest request,
        HttpResponse httpResponse,
        CancellationToken ct = default);

    Task<AuthResponse> LoginAsync(
        LoginRequest request,
        HttpResponse httpResponse,
        CancellationToken ct = default);

    Task<AuthResponse> MicrosoftLoginAsync(
        MicrosoftLoginRequest request,
        HttpResponse httpResponse,
        CancellationToken ct = default);

    Task<AuthResponse> RefreshTokenAsync(
        HttpRequest httpRequest,
        HttpResponse httpResponse,
        CancellationToken ct = default);

    Task LogoutAsync(
        HttpRequest httpRequest,
        HttpResponse httpResponse,
        CancellationToken ct = default);

    Task<UserDto?> GetCurrentUserAsync(
        ClaimsPrincipal user,
        CancellationToken ct = default);

    Task<AuthResponse> LinkMicrosoftAccountAsync(
        int userId,
        LinkMicrosoftRequest request,
        HttpResponse httpResponse,
        CancellationToken ct = default);
}
