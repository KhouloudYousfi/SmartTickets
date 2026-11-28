using Microsoft.Extensions.DependencyInjection;
using SmartTickets.Infrastructure.ML;

namespace SmartTickets.Api.DependencyInjection;

public static class SlaRiskTrainingRegistration
{
    public static IServiceCollection AddSlaRiskTrainingDbContextFactory(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton(
            new SlaRiskTrainingDbContextFactory(SlaRiskTrainingTarget.Localhost));
        return services;
    }
}
