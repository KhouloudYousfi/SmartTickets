using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using SmartTickets.Api.Middleware;

namespace SmartTickets.Tests.Api;

public sealed class CsrfOriginProtectionMiddlewareTests
{
    private static CsrfOriginProtectionMiddleware CreateMiddleware(Action next)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AllowedOrigins:0"] = "https://app.example.test",
                ["AllowedOrigins:1"] = "http://localhost:5173"
            })
            .Build();

        return new CsrfOriginProtectionMiddleware(
            _ =>
            {
                next();
                return Task.CompletedTask;
            },
            configuration);
    }

    [Fact]
    public async Task TrustedOriginCanSubmitAuthenticationPost()
    {
        var continued = false;
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Post;
        context.Request.Path = "/api/auth/refresh";
        context.Request.Headers.Origin = "https://app.example.test";

        await CreateMiddleware(() => continued = true).InvokeAsync(context);

        Assert.True(continued);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
    }

    [Theory]
    [InlineData("https://attacker.example")]
    [InlineData("null")]
    [InlineData("https://app.example.test/path")]
    public async Task UntrustedOrMalformedOriginIsRejected(string origin)
    {
        var continued = false;
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Post;
        context.Request.Path = "/api/auth/refresh";
        context.Request.Headers.Origin = origin;

        await CreateMiddleware(() => continued = true).InvokeAsync(context);

        Assert.False(continued);
        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
    }

    [Fact]
    public async Task MissingOriginIsRejectedForCookieAuthenticationPost()
    {
        var continued = false;
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Post;
        context.Request.Path = "/api/auth/logout";

        await CreateMiddleware(() => continued = true).InvokeAsync(context);

        Assert.False(continued);
        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
    }

    [Fact]
    public async Task NonAuthenticationRequestDoesNotRequireOrigin()
    {
        var continued = false;
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Post;
        context.Request.Path = "/api/tickets";

        await CreateMiddleware(() => continued = true).InvokeAsync(context);

        Assert.True(continued);
    }
}
