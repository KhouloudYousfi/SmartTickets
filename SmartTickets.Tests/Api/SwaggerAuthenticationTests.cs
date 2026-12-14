using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.OpenApi.Models;
using Moq;
using SmartTickets.Api.Controllers;
using SmartTickets.Api.OpenApi;
using Swashbuckle.AspNetCore.Swagger;

namespace SmartTickets.Tests.Api;

public sealed class SwaggerAuthenticationTests
{
    [Fact]
    public void SwaggerDocument_UsesHttpBearerAndAppliesSecurityOnlyToProtectedActions()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        var environment = new Mock<IWebHostEnvironment>();
        environment.SetupGet(value => value.ApplicationName)
            .Returns(typeof(AuthController).Assembly.GetName().Name!);
        environment.SetupGet(value => value.EnvironmentName).Returns("Development");
        environment.SetupGet(value => value.ContentRootPath).Returns(AppContext.BaseDirectory);
        environment.SetupGet(value => value.WebRootPath).Returns(AppContext.BaseDirectory);
        environment.SetupGet(value => value.ContentRootFileProvider).Returns(new NullFileProvider());
        environment.SetupGet(value => value.WebRootFileProvider).Returns(new NullFileProvider());
        services.AddSingleton(environment.Object);
        services
            .AddMvcCore()
            .AddApplicationPart(typeof(AuthController).Assembly)
            .AddApiExplorer();
        services.AddSmartTicketsSwagger();

        using var serviceProvider = services.BuildServiceProvider();
        var document = serviceProvider
            .GetRequiredService<ISwaggerProvider>()
            .GetSwagger("v1");

        var bearerScheme = Assert.Single(document.Components.SecuritySchemes);
        Assert.Equal("Bearer", bearerScheme.Key);
        Assert.Equal(SecuritySchemeType.Http, bearerScheme.Value.Type);
        Assert.Equal("bearer", bearerScheme.Value.Scheme);
        Assert.Equal("JWT", bearerScheme.Value.BearerFormat);
        Assert.Contains("raw JWT access token", bearerScheme.Value.Description);
        Assert.Contains("Bearer prefix", bearerScheme.Value.Description);

        var login = document.Paths["/api/Auth/login"].Operations[OperationType.Post];
        var register = document.Paths["/api/Auth/register"].Operations[OperationType.Post];
        var profile = document.Paths["/api/Auth/me"].Operations[OperationType.Get];
        var mlHealth = document.Paths["/api/health/ml"].Operations[OperationType.Get];

        Assert.Empty(login.Security);
        Assert.Empty(register.Security);
        Assert.Single(profile.Security);
        Assert.Contains("authenticated user", profile.Description);
        Assert.DoesNotContain(document.Paths.Keys, path => path.Contains("/api/MlTraining/", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(document.Paths.Keys, path => path.Contains("/api/debug/", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(mlHealth.Security);
        Assert.Contains("503", mlHealth.Responses.Keys);
    }
}
