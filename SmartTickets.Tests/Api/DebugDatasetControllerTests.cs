using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.ML;
using Moq;
using SmartTickets.Api.Controllers;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Data.Models;
using SmartTickets.ML.Hosting;
using SmartTickets.ML.Training.Pipelines;
using SmartTickets.ML.Training.Quality;

namespace SmartTickets.Tests.Api;

public sealed class DebugDatasetControllerTests
{
    [Fact]
    public async Task SlaRiskDatasetQuality_ReturnsCurrentQualityWithoutHistoricalVerdict()
    {
        var reportsPath = Path.Combine(Path.GetTempPath(), $"smart-tickets-dataset-quality-{Guid.NewGuid():N}");
        try
        {
            var mlContext = new MLContext(seed: 42);
            var dataView = mlContext.Data.LoadFromEnumerable(new[]
            {
                new SlaRiskData
                {
                    DateCreation = new DateTime(2026, 1, 1),
                    SlaDepasse = true
                }
            });
            var pipeline = new Mock<ITrainingPipeline>();
            pipeline.SetupGet(item => item.ModelName).Returns("SlaRisk");

            var dataProvider = new Mock<ITrainingDataProvider>();
            dataProvider
                .Setup(provider => provider.LoadTrainingDataAsync(
                    pipeline.Object,
                    mlContext,
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(dataView);

            var qualityReport = new DatasetQualityReport
            {
                ModelName = "SlaRisk",
                SampleCount = 1,
                PositiveLabelRatio = 1,
                DatasetFingerprint = "current-dataset-fingerprint",
                Warnings = ["small dataset"]
            };
            var qualityService = new Mock<IDatasetQualityService>();
            qualityService
                .Setup(service => service.AnalyzeAsync(
                    dataView,
                    "SlaRisk",
                    typeof(SlaRiskData),
                    null,
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(qualityReport);

            var environment = new Mock<IWebHostEnvironment>();
            environment.SetupGet(item => item.EnvironmentName).Returns("Development");

            using var services = new ServiceCollection()
                .AddSingleton(environment.Object)
                .AddSingleton<IEnumerable<ITrainingPipeline>>(new[] { pipeline.Object })
                .AddSingleton<ITrainingDataProvider>(dataProvider.Object)
                .AddSingleton(mlContext)
                .AddSingleton<IDatasetQualityService>(qualityService.Object)
                .AddSingleton<IOptions<MlOptions>>(Options.Create(new MlOptions { ReportsPath = reportsPath }))
                .BuildServiceProvider();

            var controller = new DebugDatasetController
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { RequestServices = services }
                }
            };

            var actionResult = await controller.SlaRiskDatasetQuality(CancellationToken.None);

            var ok = Assert.IsType<OkObjectResult>(actionResult);
            var response = Assert.IsAssignableFrom<object>(ok.Value);
            var responseType = response.GetType();

            Assert.Null(responseType.GetProperty("ChampionFingerprint"));
            Assert.Null(responseType.GetProperty("Verdict"));
            Assert.Equal("current-dataset-fingerprint", responseType.GetProperty("CurrentFingerprint")?.GetValue(response));
            Assert.Equal(1L, responseType.GetProperty("SampleCount")?.GetValue(response));
            Assert.Equal(1d, responseType.GetProperty("PositiveRate")?.GetValue(response));
            qualityService.Verify(service => service.AnalyzeAsync(
                dataView,
                "SlaRisk",
                typeof(SlaRiskData),
                null,
                It.IsAny<CancellationToken>()), Times.Once);
        }
        finally
        {
            if (Directory.Exists(reportsPath))
                Directory.Delete(reportsPath, recursive: true);
        }
    }
}
