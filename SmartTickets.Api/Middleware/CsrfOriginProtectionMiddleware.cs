namespace SmartTickets.Api.Middleware;

public sealed class CsrfOriginProtectionMiddleware
{
    private static readonly string[] DefaultOrigins =
    [
        "https://localhost:5173",
        "http://localhost:5173"
    ];

    private readonly RequestDelegate _next;
    private readonly HashSet<string> _allowedOrigins;

    public CsrfOriginProtectionMiddleware(RequestDelegate next, IConfiguration configuration)
    {
        _next = next ?? throw new ArgumentNullException(nameof(next));
        ArgumentNullException.ThrowIfNull(configuration);
        _allowedOrigins = GetAllowedOrigins(configuration)
            .Select(NormalizeOrigin)
            .Where(origin => origin is not null)
            .Select(origin => origin!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value;
        if (context.Request.Method is not ("POST" or "PUT" or "PATCH" or "DELETE")
            || path is null
            || !path.StartsWith("/api/auth/", StringComparison.OrdinalIgnoreCase))
        {
            await _next(context);
            return;
        }

        var origins = context.Request.Headers.Origin;
        if (origins.Count != 1
            || NormalizeOrigin(origins[0]) is not { } origin
            || !_allowedOrigins.Contains(origin))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new
            {
                detail = "The request origin is not allowed."
            });
            return;
        }

        await _next(context);
    }

    public static string[] GetAllowedOrigins(IConfiguration configuration) =>
        configuration.GetSection("AllowedOrigins").Get<string[]>() ?? DefaultOrigins;

    private static string? NormalizeOrigin(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || uri.UserInfo.Length != 0
            || uri.Query.Length != 0
            || uri.Fragment.Length != 0
            || uri.AbsolutePath != "/")
        {
            return null;
        }

        return uri.GetLeftPart(UriPartial.Authority).TrimEnd('/');
    }
}
