using Microsoft.AspNetCore.Mvc;
using SmartTickets.Api.Controllers;
using Xunit;

namespace SmartTickets.Tests.Api;

public sealed class DevelopmentEndpointAuthorizationTests
{
    [Theory]
    [InlineData(typeof(DebugTrainingController))]
    [InlineData(typeof(DebugDatasetController))]
    [InlineData(typeof(DevController))]
    [InlineData(typeof(RuntimeDiagnosticsController))]
    public void DevelopmentEndpoints_AreNotDiscoverableAsControllers(Type controllerType)
    {
        Assert.Single(controllerType.GetCustomAttributes(typeof(NonControllerAttribute), inherit: true));
    }
}
