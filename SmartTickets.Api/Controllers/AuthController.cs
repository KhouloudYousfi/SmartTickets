using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartTickets.Core.DTOs.Auth;
using SmartTickets.Core.Exceptions;
using SmartTickets.Core.Interfaces;

namespace SmartTickets.Api.Controllers;

// Tous les endpoints d'authentification passent par ce controller.
// Les cookies HTTPOnly pour le refresh token sont gérés dans la couche service.
[ApiController]
[Route("api/[controller]")]
[Produces("application/json")]
public class AuthController : ControllerBase
{
    private readonly IAuthService _authService;

    public AuthController(IAuthService authService)
    {
        _authService = authService;
    }

    // Création locale et ouverture immédiate de session.
    [HttpPost("register")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AuthResponse>> Register(
        [FromBody] RegisterRequest request, CancellationToken ct)
    {
        try
        {
            var response = await _authService.RegisterAsync(request, Response, ct);
            return Ok(response);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { detail = ex.Message });
        }
        catch (AccountAlreadyExistsException ex)
        {
            return Conflict(new { detail = ex.Message });
        }
    }

    // Connexion locale — vérifie le hash BCrypt côté service
    [HttpPost("login")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<AuthResponse>> Login(
        [FromBody] LoginRequest request, CancellationToken ct)
    {
        try
        {
            var response = await _authService.LoginAsync(request, Response, ct);
            return Ok(response);
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { detail = ex.Message });
        }
    }

    // Connexion via Microsoft Entra ID (OAuth 2.0 / ID Token)
    [HttpPost("microsoft/login")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<AuthResponse>> MicrosoftLogin(
        [FromBody] MicrosoftLoginRequest request, CancellationToken ct)
    {
        try
        {
            var response = await _authService.MicrosoftLoginAsync(request, Response, ct);
            return Ok(response);
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { detail = ex.Message });
        }
        catch (NotSupportedException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                detail = "Microsoft Login is disabled."
            });
        }
    }

    // Rotation du refresh token — le cookie est lu et remplacé par le service
    [HttpPost("refresh")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<AuthResponse>> Refresh(CancellationToken ct)
    {
        try
        {
            var response = await _authService.RefreshTokenAsync(Request, Response, ct);
            return Ok(response);
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { detail = ex.Message });
        }
    }

    // Déconnexion — révoque le refresh token et supprime le cookie
    [HttpPost("logout")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        await _authService.LogoutAsync(Request, Response, ct);
        return NoContent();
    }

    // Retourne le profil de l'utilisateur connecté (via le JWT)
    [HttpGet("me")]
    [Authorize]
    [ProducesResponseType(typeof(UserDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<UserDto>> Me(CancellationToken ct)
    {
        var user = await _authService.GetCurrentUserAsync(User, ct);
        if (user == null) return Unauthorized();
        return Ok(user);
    }

    // Lie un compte Microsoft au compte local existant (nécessite le mot de passe actuel)
    [HttpPost("link-microsoft")]
    [Authorize]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<AuthResponse>> LinkMicrosoft(
        [FromBody] LinkMicrosoftRequest request, CancellationToken ct)
    {
        var userIdClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userIdClaim) || !int.TryParse(userIdClaim, out var userId))
            return Unauthorized();

        try
        {
            var response = await _authService.LinkMicrosoftAccountAsync(userId, request, Response, ct);
            return Ok(response);
        }
        catch (NotSupportedException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                detail = "Microsoft Login is disabled."
            });
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { detail = ex.Message });
        }
        catch (MicrosoftAccountLinkConflictException ex)
        {
            return Conflict(new { detail = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { detail = ex.Message });
        }
    }
}
