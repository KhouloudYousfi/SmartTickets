using System.IO;
using System.Linq;
using Xunit;

namespace SmartTickets.Tests.ML
{
    /// <summary>
    /// Vérifie que les pipelines de prédiction incluent Priorite parmi les caractéristiques concaténées.
    /// </summary>
    public class PipelineConcatenationSyncTests
    {
        private static string FindRepositoryRoot()
        {
            var configuredRoot = Environment.GetEnvironmentVariable("SMARTTICKETS_REPO_ROOT");
            if (!string.IsNullOrWhiteSpace(configuredRoot)
                && Directory.Exists(Path.Combine(configuredRoot, "SmartTickets.ML")))
            {
                return Path.GetFullPath(configuredRoot);
            }

            foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            {
                var directory = new DirectoryInfo(start);
                while (directory is not null)
                {
                    if (Directory.Exists(Path.Combine(directory.FullName, "SmartTickets.ML"))
                        && File.Exists(Path.Combine(directory.FullName, "SmartTickets.sln")))
                    {
                        return directory.FullName;
                    }
                    directory = directory.Parent;
                }
            }

            throw new DirectoryNotFoundException("SmartTickets repository root was not found.");
        }

        [Fact]
        public void Pipelines_Should_Include_Priorite_InConcatenate()
        {
            var root = FindRepositoryRoot();
            var pipelinesDir = Path.Combine(root, "SmartTickets.ML", "Training", "Pipelines");
            Assert.True(Directory.Exists(pipelinesDir), $"Pipelines directory not found: {pipelinesDir}");

            var pipelineFiles = Directory.GetFiles(pipelinesDir, "*Pipeline.cs");
            Assert.NotEmpty(pipelineFiles);

            var targetFiles = new[] { "SlaRiskPipeline.cs", "SatisfactionPipeline.cs" };

            foreach (var tf in targetFiles)
            {
                var path = pipelineFiles.FirstOrDefault(f => Path.GetFileName(f).Equals(tf));
                Assert.NotNull(path);

                var content = File.ReadAllText(path);

                Assert.Contains("Concatenate(", content);

                Assert.Contains("Priorite", content);
            }
        }
    }
}
