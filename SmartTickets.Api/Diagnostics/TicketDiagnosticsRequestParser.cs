using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace SmartTickets.Api.Diagnostics;

public sealed record TicketDiagnosticsRequestResult(
    int StatusCode,
    IReadOnlyList<int>? TicketIds,
    string? Error)
{
    public bool IsValid => TicketIds is not null;
}

public static class TicketDiagnosticsRequestParser
{
    public const int MaximumRequestBodyBytes = 16 * 1024;
    public const int MaximumTicketIds = 100;

    public static async Task<TicketDiagnosticsRequestResult> ParseAsync(
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        if (request.ContentLength > MaximumRequestBodyBytes)
        {
            return TooLarge();
        }

        var bodySizeFeature = request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (bodySizeFeature is { IsReadOnly: false })
        {
            bodySizeFeature.MaxRequestBodySize = MaximumRequestBodyBytes;
        }

        var buffer = new byte[MaximumRequestBodyBytes + 1];
        var bytesRead = 0;
        while (bytesRead < buffer.Length)
        {
            var read = await request.Body
                .ReadAsync(buffer.AsMemory(bytesRead), cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            bytesRead += read;
            if (bytesRead > MaximumRequestBodyBytes)
            {
                return TooLarge();
            }
        }

        if (request.ContentLength is long contentLength && bytesRead < contentLength)
        {
            return BadRequest("Request body ended before its declared content length.");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(
                buffer.AsMemory(0, bytesRead),
                new JsonDocumentOptions { MaxDepth = 4 });
        }
        catch (JsonException)
        {
            return BadRequest("Invalid JSON body. Expected { \"ids\": [1,2,3] }.");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("ids", out var idsElement)
                || idsElement.ValueKind != JsonValueKind.Array)
            {
                return BadRequest("Expected JSON body { \"ids\": [1,2,3] }.");
            }

            var count = idsElement.GetArrayLength();
            if (count == 0)
            {
                return BadRequest("At least one ticket ID is required.");
            }

            if (count > MaximumTicketIds)
            {
                return BadRequest($"At most {MaximumTicketIds} ticket IDs are allowed.");
            }

            var ids = new int[count];
            var index = 0;
            foreach (var element in idsElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Number
                    || !element.TryGetInt32(out var id)
                    || id <= 0)
                {
                    return BadRequest("Every ticket ID must be a positive 32-bit integer.");
                }

                ids[index++] = id;
            }

            return new TicketDiagnosticsRequestResult(StatusCodes.Status200OK, ids, null);
        }
    }

    private static TicketDiagnosticsRequestResult BadRequest(string error) =>
        new(StatusCodes.Status400BadRequest, null, error);

    private static TicketDiagnosticsRequestResult TooLarge() =>
        new(StatusCodes.Status413RequestEntityTooLarge, null, "Request body exceeds the allowed size.");
}
