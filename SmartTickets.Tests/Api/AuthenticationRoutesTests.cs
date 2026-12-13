using System.Net;
using System.Net.Http;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using SmartTickets.Api.Controllers;
using SmartTickets.Core.DTOs.Auth;
using SmartTickets.Core.Interfaces;
using Moq;

namespace SmartTickets.Tests.Api;

public sealed class AuthenticationRoutesTests
{
    [Fact]
    public async Task RegistrationRouteExistsAndRemovedDevelopmentRoutesRemainUnavailable()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(options =>
            options.Listen(IPAddress.Loopback, 0, listenOptions =>
                listenOptions.Protocols = HttpProtocols.Http1));
        builder.Services
            .AddControllers()
            .AddApplicationPart(typeof(AuthController).Assembly);
        var authService = new Mock<IAuthService>();
        authService
            .Setup(service => service.RegisterAsync(
                It.IsAny<RegisterRequest>(),
                It.IsAny<Microsoft.AspNetCore.Http.HttpResponse>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AuthResponse
            {
                AccessToken = "access-token",
                User = new UserDto(),
                ExpiresAt = DateTime.UtcNow.AddMinutes(15)
            });
        builder.Services.AddSingleton(authService.Object);

        await using var app = builder.Build();
        app.MapControllers();
        await app.StartAsync();

        try
        {
            var server = app.Services.GetRequiredService<IServer>();
            var address = Assert.Single(
                server.Features.Get<IServerAddressesFeature>()!.Addresses);
            using var client = new HttpClient { BaseAddress = new Uri(address) };

            using var registrationResponse = await client.PostAsync(
                "/api/Auth/register",
                new StringContent(
                    """{"email":"user@gmail.com","password":"Password123!","nom":"User","prenom":"Test","termsAccepted":true}""",
                    Encoding.UTF8,
                    "application/json"));
            using var trainingResponse = await client.PostAsync(
                "/api/MlTraining/train-all",
                new StringContent("{}", Encoding.UTF8, "application/json"));
            using var diagnosticsResponse = await client.PostAsync(
                "/api/debug/diagnostics/tickets",
                new StringContent("{}", Encoding.UTF8, "application/json"));
            using var debugTrainingResponse = await client.PostAsync(
                "/api/debug/train-all",
                new StringContent("{}", Encoding.UTF8, "application/json"));
            using var datasetDiagnosticsResponse = await client.PostAsync(
                "/api/debug/slarisk/dataset-quality",
                new StringContent("{}", Encoding.UTF8, "application/json"));
            using var developmentTokenResponse = await client.GetAsync(
                "/api/Dev/token-for/user%40itanis.tn");
            using var runtimeDiagnosticsResponse = await client.GetAsync(
                "/api/diagnostics/runtime-identity");

            Assert.Equal(HttpStatusCode.OK, registrationResponse.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, trainingResponse.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, diagnosticsResponse.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, debugTrainingResponse.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, datasetDiagnosticsResponse.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, developmentTokenResponse.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, runtimeDiagnosticsResponse.StatusCode);
        }
        finally
        {
            await app.StopAsync();
        }
    }
}
