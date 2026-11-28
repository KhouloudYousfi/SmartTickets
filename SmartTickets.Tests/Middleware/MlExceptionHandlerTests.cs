using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using SmartTickets.Api.Middleware;
using SmartTickets.ML.Exceptions;

namespace SmartTickets.Tests.Middleware;

public sealed class MlExceptionHandlerTests
{
    [Fact]
    public async Task TryHandleAsync_DoesNotExposeMissingModelPathOrAssumeTrainingIsRequired()
    {
        const string modelPath = @"C:\private\models\SlaRisk\model.zip";
        var handler = new MlExceptionHandler(NullLogger<MlExceptionHandler>.Instance);
        var httpContext = new DefaultHttpContext();
        await using var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;

        var handled = await handler.TryHandleAsync(
            httpContext,
            new MlModelNotFoundException("SlaRisk", modelPath),
            CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, httpContext.Response.StatusCode);

        responseBody.Position = 0;
        using var reader = new StreamReader(responseBody);
        var responseJson = await reader.ReadToEndAsync();
        Assert.False(responseJson.Contains(modelPath, StringComparison.OrdinalIgnoreCase));
        using var document = JsonDocument.Parse(responseJson);
        Assert.Equal("Service ML indisponible", document.RootElement.GetProperty("title").GetString());
        Assert.Equal(
            "Le service de prédiction ML est indisponible. Consultez les journaux du serveur pour plus de détails.",
            document.RootElement.GetProperty("detail").GetString());
        Assert.Equal("SlaRisk", document.RootElement.GetProperty("modelName").GetString());
    }

    [Fact]
    public async Task TryHandleAsync_MapsTrainingFailureTo503ProblemDetails()
    {
        var handler = new MlExceptionHandler(NullLogger<MlExceptionHandler>.Instance);
        var httpContext = new DefaultHttpContext();
        await using var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;

        var handled = await handler.TryHandleAsync(
            httpContext,
            new MlTrainingException("SlaRisk", "training artifact is invalid"),
            CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, httpContext.Response.StatusCode);

        responseBody.Position = 0;
        using var document = await JsonDocument.ParseAsync(responseBody);
        var problemDetails = document.RootElement;
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, problemDetails.GetProperty("status").GetInt32());
        Assert.Equal("Service ML indisponible", problemDetails.GetProperty("title").GetString());
        Assert.Equal(
            "Le service ML n'a pas pu traiter la demande. Contactez l'administrateur du service.",
            problemDetails.GetProperty("detail").GetString());
        Assert.Equal("SlaRisk", problemDetails.GetProperty("modelName").GetString());
    }

    [Fact]
    public async Task TryHandleAsync_DoesNotExposeModelPathInSchemaMismatchResponse()
    {
        const string modelPath = @"C:\private\models\SlaRisk\model.zip";
        var handler = new MlExceptionHandler(NullLogger<MlExceptionHandler>.Instance);
        var httpContext = new DefaultHttpContext();
        await using var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;

        var handled = await handler.TryHandleAsync(
            httpContext,
            new MlFeatureSchemaMismatchException(
                "SlaRisk",
                actualFeatureSchemaVersion: 1,
                expectedFeatureSchemaVersion: 2,
                modelPath),
            CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, httpContext.Response.StatusCode);

        responseBody.Position = 0;
        using var reader = new StreamReader(responseBody);
        var responseJson = await reader.ReadToEndAsync();
        Assert.False(responseJson.Contains(modelPath, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("ré-entraînez", responseJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("supprimez", responseJson, StringComparison.OrdinalIgnoreCase);
        using var document = JsonDocument.Parse(responseJson);
        Assert.Equal("Service de prédiction indisponible", document.RootElement.GetProperty("title").GetString());
        Assert.Equal(
            "Le service de prédiction est indisponible en raison d'une incompatibilité de configuration. Contactez l'administrateur du service.",
            document.RootElement.GetProperty("detail").GetString());
        Assert.False(document.RootElement.TryGetProperty("modelName", out _));
        Assert.False(document.RootElement.TryGetProperty("actualFeatureSchemaVersion", out _));
        Assert.False(document.RootElement.TryGetProperty("expectedFeatureSchemaVersion", out _));
    }

    [Fact]
    public async Task TryHandleAsync_DoesNotExposeModelPathInTrainingFailure()
    {
        const string modelPath = @"C:\private\models\SlaRisk\metadata.json";
        var handler = new MlExceptionHandler(NullLogger<MlExceptionHandler>.Instance);
        var httpContext = new DefaultHttpContext();
        await using var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;

        var handled = await handler.TryHandleAsync(
            httpContext,
            new MlTrainingException("SlaRisk", $"Metadata at '{modelPath}' is invalid."),
            CancellationToken.None);

        Assert.True(handled);
        responseBody.Position = 0;
        using var reader = new StreamReader(responseBody);
        var responseJson = await reader.ReadToEndAsync();
        Assert.False(responseJson.Contains(modelPath, StringComparison.OrdinalIgnoreCase));
        using var document = JsonDocument.Parse(responseJson);
        Assert.Equal("Service ML indisponible", document.RootElement.GetProperty("title").GetString());
        Assert.DoesNotContain("entraînement", document.RootElement.GetProperty("detail").GetString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("invalid", document.RootElement.GetProperty("detail").GetString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("SlaRisk", document.RootElement.GetProperty("modelName").GetString());
    }

    [Fact]
    public async Task TryHandleAsync_DoesNotExposeModelPathInPredictionFailure()
    {
        const string modelPath = @"C:\private\models\SlaRisk\model.zip";
        var handler = new MlExceptionHandler(NullLogger<MlExceptionHandler>.Instance);
        var httpContext = new DefaultHttpContext();
        await using var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;

        var handled = await handler.TryHandleAsync(
            httpContext,
            new MlPredictionException("SlaRisk", $"Could not load '{modelPath}'.", ticketId: 42),
            CancellationToken.None);

        Assert.True(handled);
        responseBody.Position = 0;
        using var reader = new StreamReader(responseBody);
        var responseJson = await reader.ReadToEndAsync();
        Assert.False(responseJson.Contains(modelPath, StringComparison.OrdinalIgnoreCase));
        using var document = JsonDocument.Parse(responseJson);
        Assert.Equal("Erreur de prediction ML", document.RootElement.GetProperty("title").GetString());
        Assert.Equal(
            "La prédiction ML a échoué. Consultez les journaux du serveur pour plus de détails.",
            document.RootElement.GetProperty("detail").GetString());
        Assert.Equal("SlaRisk", document.RootElement.GetProperty("modelName").GetString());
        Assert.Equal(42, document.RootElement.GetProperty("ticketId").GetInt32());
    }

    [Theory]
    [InlineData("Predictions are available only for Open tickets (StatutId=4). Model 'SlaRisk' is not applicable for ticket 17 with status Nouveau.")]
    [InlineData("Predictions are not available before ticket creation. Model 'Satisfaction' is not applicable for ticket 17 at 2026-10-27T11:00:00.0000000Z.")]
    public async Task TryHandleAsync_UsesSafeMessageForPredictionNotApplicable(string exceptionMessage)
    {
        var handler = new MlExceptionHandler(NullLogger<MlExceptionHandler>.Instance);
        var httpContext = new DefaultHttpContext();
        await using var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;

        var handled = await handler.TryHandleAsync(
            httpContext,
            new PredictionNotApplicableException(exceptionMessage),
            CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status400BadRequest, httpContext.Response.StatusCode);

        responseBody.Position = 0;
        using var reader = new StreamReader(responseBody);
        var responseJson = await reader.ReadToEndAsync();
        Assert.DoesNotContain(exceptionMessage, responseJson, StringComparison.Ordinal);
        Assert.DoesNotContain("SlaRisk", responseJson, StringComparison.Ordinal);
        Assert.DoesNotContain("Satisfaction", responseJson, StringComparison.Ordinal);
        Assert.DoesNotContain("2026-10-27", responseJson, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(responseJson);
        Assert.Equal("Prédiction non applicable", document.RootElement.GetProperty("title").GetString());
        Assert.Equal(
            "La prédiction est disponible uniquement pour les tickets ouverts dont la date de création n'est pas future.",
            document.RootElement.GetProperty("detail").GetString());
    }
}
