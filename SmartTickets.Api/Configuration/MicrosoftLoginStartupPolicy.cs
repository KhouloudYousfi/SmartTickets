namespace SmartTickets.Api.Configuration;

public static class MicrosoftLoginStartupPolicy
{
    public static string? ResolveInstanceMode(
        IConfiguration configuration,
        bool isDevelopment,
        bool hasSharedReplayCache)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (!configuration.GetValue<bool>("AzureAd:Enabled"))
        {
            return null;
        }

        if (!Guid.TryParse(configuration["AzureAd:TenantId"], out var tenantId)
            || tenantId == Guid.Empty)
        {
            throw new InvalidOperationException(
                "Microsoft Login is enabled but AzureAd:TenantId is missing or invalid.");
        }

        if (!Guid.TryParse(configuration["AzureAd:ClientId"], out var clientId)
            || clientId == Guid.Empty)
        {
            throw new InvalidOperationException(
                "Microsoft Login is enabled but AzureAd:ClientId is missing or invalid.");
        }

        var instanceMode = configuration["AzureAd:InstanceMode"]?.Trim();
        if (string.IsNullOrWhiteSpace(instanceMode) && isDevelopment)
        {
            instanceMode = "SingleInstance";
        }

        if (string.Equals(instanceMode, "SingleInstance", StringComparison.OrdinalIgnoreCase))
        {
            return "SingleInstance";
        }

        if (string.Equals(instanceMode, "MultiInstance", StringComparison.OrdinalIgnoreCase))
        {
            if (!hasSharedReplayCache)
            {
                throw new InvalidOperationException(
                    "Microsoft Login in MultiInstance mode requires a registered shared ITokenReplayCache provider.");
            }

            return "MultiInstance";
        }

        throw new InvalidOperationException(
            "Microsoft Login requires AzureAd:InstanceMode to be SingleInstance or MultiInstance.");
    }
}
