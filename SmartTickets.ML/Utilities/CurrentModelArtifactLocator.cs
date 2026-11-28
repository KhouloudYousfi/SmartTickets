namespace SmartTickets.ML.Utilities;

public static class CurrentModelArtifactLocator
{
    public static string ResolveModelsBasePath(string? configuredPath)
    {
        var path = string.IsNullOrWhiteSpace(configuredPath) ? "Models" : configuredPath.Trim();
        return Path.IsPathRooted(path)
            ? path
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, path));
    }

    public static string ResolveConfiguredArtifactPath(string modelsBasePath, string modelName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelsBasePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelName);

        var canonicalFolder = modelName.Trim() switch
        {
            "Satisfaction" => "Satisfaction",
            "SlaRisk" => "SlaRisk",
            _ => modelName.Trim().ToLowerInvariant()
        };

        return Path.Combine(modelsBasePath, canonicalFolder, "model.zip");
    }

    public static string ResolveArtifactPath(string repoRoot, string modelName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelName);

        var canonicalPath = ResolveConfiguredArtifactPath(Path.Combine(repoRoot, "Models"), modelName);
        if (File.Exists(canonicalPath))
        {
            return canonicalPath;
        }

        throw new FileNotFoundException(
            $"Canonical ML artifact for '{modelName}' was not found at '{canonicalPath}'. Canonical-only runtime resolution is enabled; legacy fallback paths are intentionally disabled.",
            canonicalPath);
    }

    public static string ResolveMetadataPath(string repoRoot, string modelName)
    {
        var artifactPath = ResolveArtifactPath(repoRoot, modelName);
        var metadataPath = Path.Combine(Path.GetDirectoryName(artifactPath) ?? string.Empty, "metadata.json");

        if (File.Exists(metadataPath))
        {
            return metadataPath;
        }

        throw new FileNotFoundException(
            $"Canonical metadata for '{modelName}' was not found at '{metadataPath}'. Canonical-only runtime resolution is enabled; legacy metadata fallbacks are intentionally disabled.",
            metadataPath);
    }
}
