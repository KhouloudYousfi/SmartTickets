using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Interfaces;
using SmartTickets.Infrastructure.Data;
using Microsoft.AspNetCore.Hosting;

namespace SmartTickets.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[NonController]
public class DevController : ControllerBase
{
    private readonly AppDbContext _dbContext;
    private readonly ITokenService _tokenService;
    private readonly IWebHostEnvironment _env;

    public DevController(AppDbContext dbContext, ITokenService tokenService, IWebHostEnvironment env)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _tokenService = tokenService ?? throw new ArgumentNullException(nameof(tokenService));
        _env = env ?? throw new ArgumentNullException(nameof(env));
    }

    // Development-only helper: return an access token for the given email (no password).
    // Only enabled when ASPNETCORE_ENVIRONMENT=Development.
    [HttpGet("token-for/{email}")]
    public async Task<IActionResult> GetTokenFor(string email)
    {
        if (!_env.IsDevelopment())
            return NotFound();

        if (string.IsNullOrWhiteSpace(email))
            return BadRequest(new { detail = "Email required" });

        var user = await _dbContext.Set<AppUser>().FirstOrDefaultAsync(u => u.Email == email).ConfigureAwait(false);
        if (user == null)
            return NotFound(new { detail = "User not found" });

        var token = _tokenService.GenerateAccessToken(user);
        return Ok(new { accessToken = token });
    }
}
