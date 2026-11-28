using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.ML;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Training.Quality;
using Xunit;

namespace SmartTickets.Tests.ML;

public sealed class DatasetQualityServiceTests
{
    private sealed class QualityRow
    {
        public float Feature { get; set; }
        public bool Label { get; set; }
    }

    [Fact]
    public async Task AnalyzeAsync_ProducesStableFingerprint()
    {
        var service = CreateService(minSamples: 2);
        var context = new MLContext(seed: 42);
        var rows = new[]
        {
            new QualityRow { Feature = 1, Label = false },
            new QualityRow { Feature = 2, Label = true }
        };

        var first = await service.AnalyzeAsync(
            context.Data.LoadFromEnumerable(rows),
            "Test",
            typeof(QualityRow),
            "Label");
        var second = await service.AnalyzeAsync(
            context.Data.LoadFromEnumerable(rows),
            "Test",
            typeof(QualityRow),
            "Label");

        Assert.NotEmpty(first.DatasetFingerprint);
        Assert.Equal(first.DatasetFingerprint, second.DatasetFingerprint);
    }

    [Fact]
    public async Task AnalyzeAsync_BlocksNonFiniteValues()
    {
        var service = CreateService(minSamples: 1);
        var context = new MLContext(seed: 42);

        var report = await service.AnalyzeAsync(
            context.Data.LoadFromEnumerable(new[]
            {
                new QualityRow { Feature = float.NaN, Label = true }
            }),
            "Test",
            typeof(QualityRow),
            "Label");

        Assert.NotEmpty(report.BlockingIssues);
    }

    [Fact]
    public async Task AnalyzeAsync_BlocksExcessiveDuplicates()
    {
        var service = CreateService(minSamples: 2);
        var context = new MLContext(seed: 42);
        var duplicate = new QualityRow { Feature = 1, Label = true };

        var report = await service.AnalyzeAsync(
            context.Data.LoadFromEnumerable(new[] { duplicate, duplicate, duplicate }),
            "Test",
            typeof(QualityRow),
            "Label");

        Assert.Contains(report.BlockingIssues, issue => issue.Contains("Seuil bloquant"));
    }

    [Fact]
    public async Task AnalyzeAsync_UsesConfiguredMinimumPositiveCount()
    {
        var service = CreateService(minSamples: 1, minimumPositiveCount: 3);
        var context = new MLContext(seed: 42);
        var rows = Enumerable.Range(0, 5)
            .Select(index => new QualityRow { Feature = index, Label = index == 0 || index == 1 })
            .ToArray();

        var report = await service.AnalyzeAsync(
            context.Data.LoadFromEnumerable(rows),
            "Test",
            typeof(QualityRow),
            "Label");

        Assert.Contains(report.BlockingIssues, issue => issue.Contains("minimum requis : 3"));
        Assert.DoesNotContain(report.BlockingIssues, issue => issue.Contains("minimum requis : 30"));
    }

    private static DatasetQualityService CreateService(int minSamples, int minimumPositiveCount = 30)
        => new(
            new MLContext(seed: 42),
            NullLogger<DatasetQualityService>.Instance,
            Options.Create(new MlOptions
            {
                MinTrainingSamples = minSamples,
                MinimumPositiveCount = minimumPositiveCount
            }));
}
