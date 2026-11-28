using System;
using System.IO;
using SmartTickets.ML.Utilities;
using Xunit;

namespace SmartTickets.Tests.ML
{
    public class CanonicalArtifactPathTests
    {
        private static string FindRepositoryRoot()
        {
            var configuredRoot = Environment.GetEnvironmentVariable("SMARTTICKETS_REPO_ROOT");
            if (!string.IsNullOrWhiteSpace(configuredRoot)
                && File.Exists(Path.Combine(configuredRoot, "SmartTickets.sln")))
            {
                return Path.GetFullPath(configuredRoot);
            }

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

            throw new DirectoryNotFoundException("SmartTickets repository root was not found.");
        }

        [CanonicalModelArtifactFact]
        public void ResolveArtifactPath_PrefersCanonicalArtifactPath()
        {
            var repoRoot = FindRepositoryRoot();

            var artifactPath = CurrentModelArtifactLocator.ResolveArtifactPath(repoRoot, "SlaRisk");
            var expectedPath = Path.Combine(repoRoot, "Models", "SlaRisk", "model.zip");

            Assert.Equal(expectedPath, artifactPath);
            Assert.True(File.Exists(artifactPath), $"Canonical SlaRisk artifact was not found at '{artifactPath}'.");
        }

        [CanonicalModelArtifactFact]
        public void ResolveMetadataPath_PrefersCanonicalMetadataJson()
        {
            var repoRoot = FindRepositoryRoot();

            var metadataPath = CurrentModelArtifactLocator.ResolveMetadataPath(repoRoot, "Satisfaction");
            var expectedPath = Path.Combine(repoRoot, "Models", "Satisfaction", "metadata.json");

            Assert.Equal(expectedPath, metadataPath);
            Assert.True(File.Exists(metadataPath), $"Canonical Satisfaction metadata was not found at '{metadataPath}'.");
        }

        [Fact]
        public void ResolveArtifactPath_FailsClosed_WhenCanonicalArtifactIsMissing()
        {
            var tempRoot = Path.Combine(Path.GetTempPath(), "smarttickets-canonical-only-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(tempRoot, "Models", "SlaRisk"));

            try
            {
                var exception = Assert.Throws<FileNotFoundException>(() => CurrentModelArtifactLocator.ResolveArtifactPath(tempRoot, "SlaRisk"));
                Assert.Contains("Models\\SlaRisk\\model.zip", exception.FileName ?? string.Empty, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("legacy fallback", exception.Message, StringComparison.OrdinalIgnoreCase);
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
        }

        [Fact]
        public void ResolveMetadataPath_FailsClosed_WhenCanonicalMetadataIsMissing()
        {
            var tempRoot = Path.Combine(Path.GetTempPath(), "smarttickets-canonical-metadata-" + Guid.NewGuid().ToString("N"));
            var modelDir = Path.Combine(tempRoot, "Models", "Satisfaction");
            Directory.CreateDirectory(modelDir);
            var modelPath = Path.Combine(modelDir, "model.zip");
            File.WriteAllBytes(modelPath, new byte[] { 1, 2, 3 });

            try
            {
                var exception = Assert.Throws<FileNotFoundException>(() => CurrentModelArtifactLocator.ResolveMetadataPath(tempRoot, "Satisfaction"));
                Assert.Contains("Models\\Satisfaction\\metadata.json", exception.FileName ?? string.Empty, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("legacy metadata fallbacks", exception.Message, StringComparison.OrdinalIgnoreCase);
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
        }
    }
}
