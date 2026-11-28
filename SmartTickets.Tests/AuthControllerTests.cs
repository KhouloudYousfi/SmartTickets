using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using SmartTickets.Api.Controllers;
using SmartTickets.Core.DTOs.Auth;
using SmartTickets.Core.Interfaces;

namespace SmartTickets.Tests;

public sealed class AuthControllerTests
{
    [Fact]
    public async Task Login_WithValidCredentials_ReturnsAuthResponse()
    {
        var response = new AuthResponse
        {
            AccessToken = "test-access-token",
            User = new UserDto(),
            ExpiresAt = DateTime.UtcNow.AddMinutes(15)
        };
        var authService = new Mock<IAuthService>();
        authService
            .Setup(service => service.LoginAsync(
                It.IsAny<LoginRequest>(),
                It.IsAny<HttpResponse>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(response);
        var controller = CreateController(authService.Object);

        var result = await controller.Login(
            new LoginRequest { Email = "user@example.test", Password = "valid-password" },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        Assert.Same(response, ok.Value);
        authService.Verify(service => service.LoginAsync(
            It.IsAny<LoginRequest>(),
            It.IsAny<HttpResponse>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Login_WithInvalidCredentials_ReturnsUnauthorized()
    {
        var authService = new Mock<IAuthService>();
        authService
            .Setup(service => service.LoginAsync(
                It.IsAny<LoginRequest>(),
                It.IsAny<HttpResponse>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new UnauthorizedAccessException("Invalid credentials."));
        var controller = CreateController(authService.Object);

        var result = await controller.Login(
            new LoginRequest { Email = "user@example.test", Password = "wrong-password" },
            CancellationToken.None);

        Assert.IsType<UnauthorizedObjectResult>(result.Result);
    }

    [Fact]
    public async Task MicrosoftLogin_WhenDisabled_ReturnsServiceUnavailable()
    {
        var authService = new Mock<IAuthService>();
        authService
            .Setup(service => service.MicrosoftLoginAsync(
                It.IsAny<MicrosoftLoginRequest>(),
                It.IsAny<HttpResponse>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new NotSupportedException());
        var controller = CreateController(authService.Object);

        var result = await controller.MicrosoftLogin(
            new MicrosoftLoginRequest { IdToken = "untrusted-token" },
            CancellationToken.None);

        var unavailable = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, unavailable.StatusCode);
    }

    private static AuthController CreateController(IAuthService authService)
    {
        var controller = new AuthController(authService)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            }
        };
        return controller;
    }
}
