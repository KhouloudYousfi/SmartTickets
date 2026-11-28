using System.Text;
using Microsoft.AspNetCore.Http;
using SmartTickets.Api.Diagnostics;

namespace SmartTickets.Tests.Api;

public sealed class TicketDiagnosticsRequestParserTests
{
    [Fact]
    public async Task ParseAsync_AcceptsPositiveIntegerIds()
    {
        var result = await TicketDiagnosticsRequestParser.ParseAsync(
            CreateRequest("""{"ids":[1,25,300,2147483647]}"""),
            CancellationToken.None);

        Assert.True(result.IsValid);
        Assert.Equal(StatusCodes.Status200OK, result.StatusCode);
        Assert.Equal(new[] { 1, 25, 300, int.MaxValue }, result.TicketIds);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{\"ticketIds\":[1]}")]
    [InlineData("[]")]
    [InlineData("{\"ids\":[]}")]
    public async Task ParseAsync_RejectsInvalidRequestShapes(string body)
    {
        var result = await TicketDiagnosticsRequestParser.ParseAsync(
            CreateRequest(body),
            CancellationToken.None);

        Assert.False(result.IsValid);
        Assert.Equal(StatusCodes.Status400BadRequest, result.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    [Fact]
    public async Task ParseAsync_RejectsNonIntegerIds()
    {
        var result = await TicketDiagnosticsRequestParser.ParseAsync(
            CreateRequest("""{"ids":[1,"2"]}"""),
            CancellationToken.None);

        Assert.False(result.IsValid);
        Assert.Equal(StatusCodes.Status400BadRequest, result.StatusCode);
    }

    [Theory]
    [InlineData("""{"ids":[0]}""")]
    [InlineData("""{"ids":[-3]}""")]
    [InlineData("""{"ids":[2147483648]}""")]
    public async Task ParseAsync_RejectsNonPositiveOrOutOfRangeIds(string body)
    {
        var result = await TicketDiagnosticsRequestParser.ParseAsync(
            CreateRequest(body),
            CancellationToken.None);

        Assert.False(result.IsValid);
        Assert.Equal(StatusCodes.Status400BadRequest, result.StatusCode);
    }

    [Fact]
    public async Task ParseAsync_RejectsExcessiveIdCount()
    {
        var ids = string.Join(",", Enumerable.Range(1, TicketDiagnosticsRequestParser.MaximumTicketIds + 1));
        var result = await TicketDiagnosticsRequestParser.ParseAsync(
            CreateRequest($"{{\"ids\":[{ids}]}}"),
            CancellationToken.None);

        Assert.False(result.IsValid);
        Assert.Equal(StatusCodes.Status400BadRequest, result.StatusCode);
    }

    [Fact]
    public async Task ParseAsync_AcceptsMaximumIdCount()
    {
        var ids = string.Join(",", Enumerable.Range(1, TicketDiagnosticsRequestParser.MaximumTicketIds));
        var result = await TicketDiagnosticsRequestParser.ParseAsync(
            CreateRequest($"{{\"ids\":[{ids}]}}"),
            CancellationToken.None);

        Assert.True(result.IsValid);
        Assert.Equal(TicketDiagnosticsRequestParser.MaximumTicketIds, result.TicketIds?.Count);
    }

    [Fact]
    public async Task ParseAsync_RejectsExcessiveRequestBodySize()
    {
        var result = await TicketDiagnosticsRequestParser.ParseAsync(
            CreateRequest(new string(' ', TicketDiagnosticsRequestParser.MaximumRequestBodyBytes + 1)),
            CancellationToken.None);

        Assert.False(result.IsValid);
        Assert.Equal(StatusCodes.Status413RequestEntityTooLarge, result.StatusCode);
    }

    [Fact]
    public async Task ParseAsync_AcceptsMaximumRequestBodySize()
    {
        const string validJson = """{"ids":[1]}""";
        var body = validJson + new string(' ', TicketDiagnosticsRequestParser.MaximumRequestBodyBytes - validJson.Length);
        var result = await TicketDiagnosticsRequestParser.ParseAsync(
            CreateRequest(body),
            CancellationToken.None);

        Assert.True(result.IsValid);
        Assert.Equal(StatusCodes.Status200OK, result.StatusCode);
        Assert.Equal(new[] { 1 }, result.TicketIds);
    }

    [Fact]
    public async Task ParseAsync_RejectsBodyShorterThanItsDeclaredContentLength()
    {
        var request = CreateRequest("""{"ids":[1]}""");
        request.ContentLength = request.Body.Length + 1;

        var result = await TicketDiagnosticsRequestParser.ParseAsync(request, CancellationToken.None);

        Assert.False(result.IsValid);
        Assert.Equal(StatusCodes.Status400BadRequest, result.StatusCode);
    }

    [Fact]
    public async Task ParseAsync_PropagatesCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => TicketDiagnosticsRequestParser.ParseAsync(
                CreateRequest("""{"ids":[1]}"""),
                cancellation.Token));
    }

    private static HttpRequest CreateRequest(string body)
    {
        var request = new DefaultHttpContext().Request;
        var bytes = Encoding.UTF8.GetBytes(body);
        request.Body = new MemoryStream(bytes);
        request.ContentLength = bytes.Length;
        return request;
    }
}
