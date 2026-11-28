using System;
using System.IO;
using Microsoft.Extensions.Options;
using Xunit;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Training.Pipelines;

namespace SmartTickets.Tests.ML;

public class SlaRiskPipelineTests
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

    [Fact]
    public void BuildPipeline_UsesConfiguredSampleWeightAndTrainerSeed()
    {
        var pipelinePath = Path.Combine(
            FindRepositoryRoot(),
            "SmartTickets.ML",
            "Training",
            "Pipelines",
            "SlaRiskPipeline.cs");

        var source = File.ReadAllText(pipelinePath);

        Assert.Contains("ExampleWeightColumnName = nameof(SlaRiskData.SampleWeight)", source);
        Assert.Contains("Seed = GetInt(hyperparams, \"seed\", 42)", source);
    }

    [Fact]
    public void FeatureAblationPipeline_RejectsOutcomeFeatures()
    {
        var options = Options.Create(new MlOptions());

        Assert.Throws<InvalidOperationException>(() =>
            SlaRiskPipeline.CreateFeatureAblationPipeline(options, ["DureeReelleMinutes"]));
    }

    [Fact]
    public void ModelInputContractDescriptorsFollowTheCanonicalPipelineFeatures()
    {
        var descriptors = SlaRiskPipeline.GetModelInputContractDescriptors();
        var featureDescriptors = descriptors.Where(value => value.StartsWith("feature=", StringComparison.Ordinal)).ToArray();

        Assert.Equal(23, SlaRiskPipeline.FinalFeatureNames.Length);
        Assert.Equal(SlaRiskPipeline.FinalFeatureNames.Length, featureDescriptors.Length);
        for (var index = 0; index < SlaRiskPipeline.FinalFeatureNames.Length; index++)
        {
            Assert.Contains($"feature={SlaRiskPipeline.FinalFeatureNames[index]}|order={index}", featureDescriptors[index], StringComparison.Ordinal);
        }

        Assert.Contains(featureDescriptors, value => value.Contains("source=CategorieId|sourceType=System.Single", StringComparison.Ordinal));
        Assert.Contains(featureDescriptors, value => value.Contains("transform=MapValueToKey>OneHotEncoding:Indicator", StringComparison.Ordinal));
    }
}
