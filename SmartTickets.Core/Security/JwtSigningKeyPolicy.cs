using System.Text;

namespace SmartTickets.Core.Security;

public static class JwtSigningKeyPolicy
{
    private static readonly string[] PlaceholderMarkers =
    [
        "changeme",
        "default",
        "development",
        "demosecret",
        "example",
        "insecure",
        "placeholder",
        "password",
        "replace",
        "sample",
        "yoursecret",
        "yourkey"
    ];

    public static string RequireValid(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret)
            || Encoding.UTF8.GetByteCount(secret) < 32
            || IsManifestlyWeak(secret))
        {
            throw new InvalidOperationException(
                "JWT signing secret is missing, too short, or uses a known placeholder or weak pattern. Configure a secure secret.");
        }

        return secret;
    }

    private static bool IsManifestlyWeak(string secret)
    {
        var normalized = new string(secret
            .Where(char.IsLetterOrDigit)
            .Select(char.ToLowerInvariant)
            .ToArray());

        if (normalized.Length == 0
            || normalized.Distinct().Count() < 8
            || PlaceholderMarkers.Any(normalized.Contains))
        {
            return true;
        }

        for (var patternLength = 1; patternLength <= 8 && patternLength < normalized.Length; patternLength++)
        {
            var repeatsPattern = true;
            for (var index = patternLength; index < normalized.Length; index++)
            {
                if (normalized[index] != normalized[index % patternLength])
                {
                    repeatsPattern = false;
                    break;
                }
            }

            if (repeatsPattern)
            {
                return true;
            }
        }

        return HasLongSequentialRun(normalized);
    }

    private static bool HasLongSequentialRun(string value)
    {
        var runLength = 1;
        var direction = 0;

        for (var index = 1; index < value.Length; index++)
        {
            var difference = value[index] - value[index - 1];
            var currentDirection = Math.Sign(difference);
            if (Math.Abs(difference) == 1
                && (direction == 0 || currentDirection == direction))
            {
                runLength++;
                direction = currentDirection;
                if (runLength >= 12)
                {
                    return true;
                }
            }
            else
            {
                runLength = 1;
                direction = 0;
            }
        }

        return false;
    }
}
