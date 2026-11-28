using Xunit;

namespace SmartTickets.Tests.ML;

public sealed class CanonicalModelArtifactFactAttribute : FactAttribute
{
    public CanonicalModelArtifactFactAttribute()
    {
        if (!CanonicalModelArtifactAvailability.HasCanonicalPairs())
        {
            Skip = "Canonical ML model ZIP and metadata pairs are not available in this environment.";
        }
    }
}

public sealed class CanonicalModelArtifactTheoryAttribute : TheoryAttribute
{
    public CanonicalModelArtifactTheoryAttribute()
    {
        if (!CanonicalModelArtifactAvailability.HasCanonicalPairs())
        {
            Skip = "Canonical ML model ZIP and metadata pairs are not available in this environment.";
        }
    }
}

internal static class CanonicalModelArtifactAvailability
{
    public static bool HasCanonicalPairs()
    {
        var configuredRoot = Environment.GetEnvironmentVariable("SMARTTICKETS_REPO_ROOT");
        var root = string.IsNullOrWhiteSpace(configuredRoot)
            ? FindRepositoryRoot()
            : Path.GetFullPath(configuredRoot);

        if (root is null)
        {
            return false;
        }

        foreach (var modelName in new[] { "SlaRisk", "Satisfaction" })
        {
            var modelDirectory = Path.Combine(root, "Models", modelName);
            if (!File.Exists(Path.Combine(modelDirectory, "model.zip"))
                || !File.Exists(Path.Combine(modelDirectory, "metadata.json")))
            {
                return false;
            }
        }

        return true;
    }

    private static string? FindRepositoryRoot()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var directory = new DirectoryInfo(start);
            while (directory is not null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "SmartTickets.sln")))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }
        }

        return null;
    }
}
