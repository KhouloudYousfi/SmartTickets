using Microsoft.AspNetCore.Http;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace SmartTickets.Tests;

public sealed class RefreshTokenCookieOptionsTests
{
    [Theory]
    [InlineData("http", "samesite=lax", false)]
    [InlineData("https", "samesite=none", true)]
    public async Task GenerateAuthResponse_UsesBrowserCompatibleCookiePolicy(
        string scheme,
        string expectedSameSite,
        bool expectedSecure)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var db = new AppDbContext(options);
        var user = new AppUser
        {
            Id = 42,
            Email = "auth-test@example.test",
            Nom = "Test",
            Prenom = "Auth",
            AuthProvider = AuthProvider.Local,
            IsActive = true,
            IsEmailVerified = true
        };
        db.AppUsers.Add(user);
        await db.SaveChangesAsync();

        var httpContext = new DefaultHttpContext();
        httpContext.Request.Scheme = scheme;
        var accessor = new HttpContextAccessor { HttpContext = httpContext };
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:SecretKey"] = "test-only-signing-key-with-at-least-32-bytes",
                ["Jwt:Issuer"] = "SmartTicketsApi",
                ["Jwt:Audience"] = "SmartTicketsClient",
                ["Jwt:AccessTokenExpirationMinutes"] = "15",
                ["Jwt:RefreshTokenExpirationDays"] = "7"
            })
            .Build();
        var tokenService = new TokenService(db, configuration, accessor);

        await tokenService.GenerateAuthResponseAsync(user, httpContext.Response);

        var cookie = httpContext.Response.Headers.SetCookie.ToString();
        Assert.NotEmpty(cookie);
        Assert.Contains(expectedSameSite, cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(expectedSecure, cookie.Contains("; secure", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("; httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api/auth", cookie, StringComparison.OrdinalIgnoreCase);
    }
}
