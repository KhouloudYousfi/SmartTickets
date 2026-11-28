using SmartTickets.Core.Security;

namespace SmartTickets.Api.Configuration;

public static class JwtSecretConfiguration
{
    public const string EnvironmentVariableName = "SMARTTICKETS_JWT_SECRET";

    public static string Resolve(
        string? environmentSecret,
        string? developmentUserSecret,
        bool isDevelopment)
    {
        var secret = !string.IsNullOrWhiteSpace(environmentSecret)
            ? environmentSecret
            : isDevelopment
                ? developmentUserSecret
                : null;

        return JwtSigningKeyPolicy.RequireValid(secret);
    }
}
