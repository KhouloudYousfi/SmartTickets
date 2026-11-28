using Microsoft.Extensions.DependencyInjection;
using SmartTickets.Api.DependencyInjection;
using SmartTickets.Infrastructure.ML;

namespace SmartTickets.Tests.Api;

public sealed class SlaRiskTrainingRegistrationTests
{
    [Fact]
    public void ApiRegistrationUsesLocalhostTrainingTarget()
    {
        using var provider = new ServiceCollection()
            .AddSlaRiskTrainingDbContextFactory()
            .BuildServiceProvider();

        var factory = provider.GetRequiredService<SlaRiskTrainingDbContextFactory>();

        Assert.Equal(SlaRiskTrainingTarget.Localhost, factory.Target);
    }
}
