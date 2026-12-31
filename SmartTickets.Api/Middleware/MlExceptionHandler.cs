using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using SmartTickets.ML.Exceptions;

namespace SmartTickets.Api.Middleware;

/// <summary>
/// Gestionnaire global des exceptions ML prises en charge.
/// Convertit ces exceptions en réponses ProblemDetails adaptées.
/// </summary>
public class MlExceptionHandler : IExceptionHandler
{
    private const int ClientClosedRequestStatusCode = 499;
    private const string SqlCancellationMessage = "Operation cancelled by user";

    private readonly ILogger<MlExceptionHandler> _logger;

    public MlExceptionHandler(ILogger<MlExceptionHandler> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (httpContext.RequestAborted.IsCancellationRequested
            && IsRequestCancellation(exception))
        {
            httpContext.Response.StatusCode = ClientClosedRequestStatusCode;
            _logger.LogInformation(
                "Request was canceled while processing. TraceId={TraceId} ExceptionType={ExceptionType}",
                httpContext.TraceIdentifier,
                exception.GetType().Name);
            return true;
        }

        switch (exception)
        {
            case MlModelNotFoundException notFoundEx:
                _logger.LogWarning(notFoundEx, "Modele ML non trouve : {ModelName}", notFoundEx.ModelName);

                var notFoundDetails = new ProblemDetails
                {
                    Status = StatusCodes.Status503ServiceUnavailable,
                    Title = "Service ML indisponible",
                    Detail = "Le service de prédiction ML est indisponible. Consultez les journaux du serveur pour plus de détails."
                };
                notFoundDetails.Extensions["modelName"] = notFoundEx.ModelName;

                httpContext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                await httpContext.Response.WriteAsJsonAsync(notFoundDetails, cancellationToken).ConfigureAwait(false);
                return true;

            case MlFeatureSchemaMismatchException schemaEx:
                _logger.LogError(schemaEx, "Schema de features ML incompatible pour le modele {ModelName}. Version attendue {ExpectedVersion}, version trouvee {ActualVersion}", schemaEx.ModelName, schemaEx.ExpectedFeatureSchemaVersion, schemaEx.ActualFeatureSchemaVersion);

                var schemaDetails = new ProblemDetails
                {
                    Status = StatusCodes.Status503ServiceUnavailable,
                    Title = "Service de prédiction indisponible",
                    Detail = "Le service de prédiction est indisponible en raison d'une incompatibilité de configuration. Contactez l'administrateur du service."
                };

                httpContext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                await httpContext.Response.WriteAsJsonAsync(schemaDetails, cancellationToken).ConfigureAwait(false);
                return true;

            case PredictionNotApplicableException notApplicableEx:
                _logger.LogWarning(notApplicableEx, "Prediction non applicable pour le ticket demande.");

                var notApplicableDetails = new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Prédiction non applicable",
                    Detail = "La prédiction est disponible uniquement pour les tickets ouverts dont la date de création n'est pas future."
                };

                httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
                await httpContext.Response.WriteAsJsonAsync(notApplicableDetails, cancellationToken).ConfigureAwait(false);
                return true;

            case MlPredictionException predEx:
                _logger.LogError(predEx, "Erreur de prediction ML sur ticket {TicketId} pour le modele {ModelName}", predEx.TicketId, predEx.ModelName);

                var predDetails = new ProblemDetails
                {
                    Status = StatusCodes.Status500InternalServerError,
                    Title = "Erreur de prediction ML",
                    Detail = "La prédiction ML a échoué. Consultez les journaux du serveur pour plus de détails."
                };
                predDetails.Extensions["modelName"] = predEx.ModelName;
                if (predEx.TicketId.HasValue)
                {
                    predDetails.Extensions["ticketId"] = predEx.TicketId.Value;
                }

                httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
                await httpContext.Response.WriteAsJsonAsync(predDetails, cancellationToken).ConfigureAwait(false);
                return true;

            case MlTrainingException trainEx:
                _logger.LogError(trainEx, "Erreur d'entrainement ML pour le modele {ModelName}", trainEx.ModelName);

                var trainDetails = new ProblemDetails
                {
                    Status = StatusCodes.Status503ServiceUnavailable,
                    Title = "Service ML indisponible",
                    Detail = "Le service ML n'a pas pu traiter la demande. Contactez l'administrateur du service."
                };
                trainDetails.Extensions["modelName"] = trainEx.ModelName;

                httpContext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                await httpContext.Response.WriteAsJsonAsync(trainDetails, cancellationToken).ConfigureAwait(false);
                return true;

            default:
                // Tout autre type d'exception -> passer la main au handler suivant / par defaut
                return false;
        }
    }

    private static bool IsRequestCancellation(Exception exception) =>
        exception is OperationCanceledException
        || exception is SqlException sqlException
            && sqlException.Message.Contains(SqlCancellationMessage, StringComparison.OrdinalIgnoreCase);
}
