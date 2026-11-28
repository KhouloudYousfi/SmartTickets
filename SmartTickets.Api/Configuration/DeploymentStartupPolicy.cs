namespace SmartTickets.Api.Configuration;

public static class DeploymentStartupPolicy
{
    public static void Validate(bool isDevelopment, IReadOnlyCollection<string> allowedOrigins)
    {
        ArgumentNullException.ThrowIfNull(allowedOrigins);
        if (isDevelopment)
        {
            return;
        }

        if (allowedOrigins.Count == 0)
        {
            throw new InvalidOperationException(
                "AllowedOrigins must contain at least one public HTTPS origin outside Development.");
        }

        foreach (var origin in allowedOrigins)
        {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                || uri.Scheme != Uri.UriSchemeHttps
                || uri.UserInfo.Length != 0
                || uri.Port is 80)
            {
                throw new InvalidOperationException(
                    "AllowedOrigins must contain only absolute HTTPS origins when running outside Development.");
            }

            if (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                || uri.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)
                || uri.Host.Equals("::1", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "Localhost origins are not allowed outside Development.");
            }
        }
    }
}
