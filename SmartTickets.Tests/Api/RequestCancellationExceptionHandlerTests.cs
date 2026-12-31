using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using SmartTickets.Api.Middleware;

namespace SmartTickets.Tests.Api;

public sealed class RequestCancellationExceptionHandlerTests
{
    [Fact]
    public async Task TryHandleAsync_HandlesCancellationOnlyWhenRequestWasAborted()
    {
        var handler = new MlExceptionHandler(NullLogger<MlExceptionHandler>.Instance);
        var context = new DefaultHttpContext();
        using var requestCancellation = new CancellationTokenSource();
        requestCancellation.Cancel();
        context.RequestAborted = requestCancellation.Token;

        var handled = await handler.TryHandleAsync(
            context,
            new OperationCanceledException(),
            CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(499, context.Response.StatusCode);
    }

    [Fact]
    public async Task TryHandleAsync_DoesNotHandleCancellationWhenRequestIsActive()
    {
        var handler = new MlExceptionHandler(NullLogger<MlExceptionHandler>.Instance);
        var context = new DefaultHttpContext();

        var handled = await handler.TryHandleAsync(
            context,
            new OperationCanceledException(),
            CancellationToken.None);

        Assert.False(handled);
    }
}
