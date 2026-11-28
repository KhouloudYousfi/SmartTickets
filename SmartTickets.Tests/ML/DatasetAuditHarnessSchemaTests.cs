using SmartTickets.ML.Training.Quality;
using Xunit;

namespace SmartTickets.Tests.ML;

public class DatasetAuditHarnessSchemaTests
{
    [Fact]
    public void CompareFeatureSchema_RejectsArtifactOrderMismatch()
    {
        var production = new[] { "A", "B", "C" };
        var artifact = new[] { "B", "A", "C" };
        var metadata = new[] { "A", "B", "C" };

        var result = DatasetAuditHarness.CompareFeatureSchema(production, artifact, metadata, 1);

        Assert.False(result.Pass);
        Assert.Equal("FAIL_WITH_EXACT_DIFF", result.Result);
        Assert.Contains("Artifact schema differs from production", string.Join(";", result.Differences));
    }

    [Fact]
    public void CompareFeatureSchema_RejectsInvalidSchemaVersion()
    {
        var production = new[] { "A", "B", "C" };
        var artifact = new[] { "A", "B", "C" };
        var metadata = new[] { "A", "B", "C" };

        var result = DatasetAuditHarness.CompareFeatureSchema(production, artifact, metadata, 0);

        Assert.False(result.Pass);
        Assert.Contains("FeatureSchemaVersion must be positive", string.Join(";", result.Differences));
    }

    [Fact]
    public void CompareFeatureSchema_RejectsEmptyMetadataSchema()
    {
        var production = new[] { "A", "B", "C" };
        var artifact = new[] { "A", "B", "C" };
        var metadata = Array.Empty<string>();

        var result = DatasetAuditHarness.CompareFeatureSchema(production, artifact, metadata, 1);

        Assert.False(result.Pass);
        Assert.Contains("Production and metadata feature lists are not an exact match", string.Join(";", result.Differences));
    }
}
