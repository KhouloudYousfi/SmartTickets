using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartTickets.Api.Controllers;
using Xunit;

namespace SmartTickets.Tests.Api;

public sealed class CompanyDataAuthorizationTests
{
    [Theory]
    [InlineData(typeof(AnalyticsController))]
    [InlineData(typeof(ReportController))]
    public void CompanyWideReadControllers_RequireAuthenticationWithoutRole(Type controllerType)
    {
        var authorize = Assert.Single(
            controllerType.GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true));

        Assert.Null(((AuthorizeAttribute)authorize).Roles);
    }

    [Theory]
    [InlineData(nameof(PredictionsController.GetPredictions))]
    [InlineData(nameof(PredictionsController.GetRanking))]
    [InlineData(nameof(PredictionsController.GetDashboard))]
    [InlineData(nameof(PredictionsController.GetSlaDashboard))]
    [InlineData(nameof(PredictionsController.GetSatisfactionDashboard))]
    public void BusinessPredictionEndpoints_InheritAuthenticatedAccessWithoutRole(string methodName)
    {
        var method = typeof(PredictionsController).GetMethod(methodName);
        Assert.NotNull(method);
        var controllerAuthorization = Assert.Single(
            typeof(PredictionsController).GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true));
        Assert.Null(((AuthorizeAttribute)controllerAuthorization).Roles);

        Assert.DoesNotContain(
            method!.GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
                .Cast<AuthorizeAttribute>(),
            authorization => !string.IsNullOrEmpty(authorization.Roles));
    }

    [Fact]
    public void RankingDiagnosticEndpointIsNotExposed()
    {
        var method = typeof(PredictionsController).GetMethod(nameof(PredictionsController.GetRankingDiagnostic));
        Assert.NotNull(method);
        Assert.NotNull(method!.GetCustomAttributes(typeof(NonActionAttribute), inherit: true).SingleOrDefault());
    }
}
