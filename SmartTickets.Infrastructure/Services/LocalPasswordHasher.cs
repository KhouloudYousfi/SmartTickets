using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;

namespace SmartTickets.Infrastructure.Services;

internal static partial class LocalPasswordHasher
{
    private const int DefaultWorkFactor = 11;
    private const int MinimumWorkFactor = 10;
    private const int MaximumWorkFactor = 16;

    [GeneratedRegex(@"^\$2[aby]\$(\d{2})\$[./A-Za-z0-9]{53}$", RegexOptions.CultureInvariant)]
    private static partial Regex BcryptHashPattern();

    public static string Hash(string password, IConfiguration configuration)
    {
        var configuredValue = configuration["Auth:BCryptWorkFactor"];
        var workFactor = int.TryParse(configuredValue, out var configuredWorkFactor)
            && configuredWorkFactor >= MinimumWorkFactor
            && configuredWorkFactor <= MaximumWorkFactor
                ? configuredWorkFactor
                : DefaultWorkFactor;

        return BCrypt.Net.BCrypt.HashPassword(password, workFactor);
    }

    public static bool Verify(string? suppliedPassword, string? storedHash)
    {
        if (string.IsNullOrEmpty(suppliedPassword)
            || string.IsNullOrWhiteSpace(storedHash)
            || !BcryptHashPattern().Match(storedHash).Success
            || !int.TryParse(storedHash.AsSpan(4, 2), out var workFactor)
            || workFactor is < MinimumWorkFactor or > MaximumWorkFactor
            || Encoding.UTF8.GetByteCount(suppliedPassword) > 72)
        {
            return false;
        }

        try
        {
            return BCrypt.Net.BCrypt.Verify(suppliedPassword, storedHash);
        }
        catch (BCrypt.Net.SaltParseException)
        {
            return false;
        }
    }

    public static bool IsValidForBcrypt(string? password) =>
        !string.IsNullOrEmpty(password)
        && password.Length >= 8
        && Encoding.UTF8.GetByteCount(password) <= 72;
}
