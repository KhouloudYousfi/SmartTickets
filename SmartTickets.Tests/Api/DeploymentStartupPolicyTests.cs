using SmartTickets.Api.Configuration;

namespace SmartTickets.Tests.Api;

public sealed class DeploymentStartupPolicyTests
{
    [Fact]
    public void Development_AllowsLocalOrigins()
    {
        DeploymentStartupPolicy.Validate(
            isDevelopment: true,
            allowedOrigins: ["http://localhost:5173"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("http://app.example.test")]
    [InlineData("https://localhost:5173")]
    [InlineData("https://127.0.0.1")]
    public void DeployedEnvironmentRejectsUnsafeOrigins(string origin)
    {
        var origins = string.IsNullOrWhiteSpace(origin)
            ? Array.Empty<string>()
            : new[] { origin };

        Assert.Throws<InvalidOperationException>(() =>
            DeploymentStartupPolicy.Validate(
                isDevelopment: false,
                allowedOrigins: origins));
    }

    [Fact]
    public void DeployedEnvironmentAcceptsPublicHttpsOrigin()
    {
        DeploymentStartupPolicy.Validate(
            isDevelopment: false,
            allowedOrigins: ["https://tickets.example.test"]);
    }
}
