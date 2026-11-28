using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Hosting;
using Microsoft.ML;
using Moq;
using SmartTickets.Api.Controllers;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Hosting;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Training.Pipelines;
using SmartTickets.ML.Training.Trainers;
using System.Reflection;

namespace SmartTickets.Tests.Api;

public sealed class MlTrainingProductionGuardTests
{
    [Fact]
    public async Task ProductionTrainingEndpointsAreClosedWithoutExplicitOptIn()
    {
        var trainer = new Mock<ITrainerService>();
        var dataProvider = new Mock<ITrainingDataProvider>();
        var controller = CreateController(
            "Production",
            allowTrainingOutsideDevelopment: false,
            trainer.Object,
            dataProvider.Object);

        Assert.IsType<NotFoundResult>(await controller.TrainAll(CancellationToken.None));
        Assert.IsType<NotFoundResult>(await controller.TrainSpecific("SlaRisk", CancellationToken.None));
        trainer.VerifyNoOtherCalls();
        dataProvider.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("Development", false)]
    [InlineData("Production", true)]
    public async Task DevelopmentAndExplicitOptInCanReachExistingTrainingWorkflow(
        string environmentName,
        bool allowTrainingOutsideDevelopment)
    {
        var controller = CreateController(
            environmentName,
            allowTrainingOutsideDevelopment,
            new Mock<ITrainerService>().Object,
            new Mock<ITrainingDataProvider>().Object);

        var response = Assert.IsType<OkObjectResult>(
            await controller.TrainAll(CancellationToken.None));

        Assert.Empty(Assert.IsAssignableFrom<IEnumerable<object>>(response.Value!));
    }

    [Fact]
    public void TrainingControllerIsNotDiscoverableAsAnHttpController()
    {
        Assert.Single(
            typeof(MlTrainingController).GetCustomAttributes(typeof(NonControllerAttribute), inherit: true));
    }

    private static MlTrainingController CreateController(
        string environmentName,
        bool allowTrainingOutsideDevelopment,
        ITrainerService trainer,
        ITrainingDataProvider dataProvider)
    {
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(value => value.EnvironmentName).Returns(environmentName);

        return new MlTrainingController(
            trainer,
            Array.Empty<ITrainingPipeline>(),
            dataProvider,
            new MLContext(seed: 0),
            NullLogger<MlTrainingController>.Instance,
            environment.Object,
            Options.Create(new MlOptions
            {
                AllowTrainingOutsideDevelopment = allowTrainingOutsideDevelopment
            }));
    }
}
