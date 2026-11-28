using Microsoft.Extensions.Configuration;
using SmartTickets.Api.Configuration;
using Xunit;

namespace SmartTickets.Tests.Api;

public sealed class MicrosoftLoginStartupPolicyTests
{
    [Fact]
    public void DisabledMicrosoftLoginDoesNotRequireConfigurationOrReplayCache()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AzureAd:InstanceMode"] = "MultiInstance"
            })
            .Build();

        Assert.Null(MicrosoftLoginStartupPolicy.ResolveInstanceMode(
            configuration,
            isDevelopment: false,
            hasSharedReplayCache: false));
    }

    [Fact]
    public void EnabledMicrosoftLoginRejectsMissingTenantOrClient()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AzureAd:Enabled"] = "true"
            })
            .Build();

        Assert.Throws<InvalidOperationException>(() =>
            MicrosoftLoginStartupPolicy.ResolveInstanceMode(
                configuration,
                isDevelopment: true,
                hasSharedReplayCache: false));
    }

    [Fact]
    public void MultiInstanceMicrosoftLoginRequiresSharedReplayCache()
    {
        var configuration = EnabledConfiguration("MultiInstance");

        Assert.Throws<InvalidOperationException>(() =>
            MicrosoftLoginStartupPolicy.ResolveInstanceMode(
                configuration,
                isDevelopment: false,
                hasSharedReplayCache: false));
    }

    [Fact]
    public void EnabledDevelopmentMicrosoftLoginDefaultsToSingleInstance()
    {
        var configuration = EnabledConfiguration(instanceMode: null);

        Assert.Equal("SingleInstance", MicrosoftLoginStartupPolicy.ResolveInstanceMode(
            configuration,
            isDevelopment: true,
            hasSharedReplayCache: false));
    }

    private static IConfiguration EnabledConfiguration(string? instanceMode)
    {
        var values = new Dictionary<string, string?>
        {
            ["AzureAd:Enabled"] = "true",
            ["AzureAd:TenantId"] = Guid.NewGuid().ToString("D"),
            ["AzureAd:ClientId"] = Guid.NewGuid().ToString("D")
        };
        if (instanceMode is not null)
        {
            values["AzureAd:InstanceMode"] = instanceMode;
        }

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }
}
