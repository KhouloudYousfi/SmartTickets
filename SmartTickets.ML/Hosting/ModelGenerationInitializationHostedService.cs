using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SmartTickets.ML.Exceptions;
using SmartTickets.ML.Interfaces;

namespace SmartTickets.ML.Hosting;

public sealed class ModelGenerationInitializationHostedService : IHostedService
{
    private readonly IModelGenerationRuntime _runtime;
    private readonly ILogger<ModelGenerationInitializationHostedService> _logger;

    public ModelGenerationInitializationHostedService(
        IModelGenerationRuntime runtime,
        ILogger<ModelGenerationInitializationHostedService> logger)
    {
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _runtime.InitializeAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (
            ex is FileNotFoundException
            or InvalidDataException
            or MlTrainingException
            or MlFeatureSchemaMismatchException)
        {
            _logger.LogWarning(
                ex,
                "ML model initialization was unavailable. The API will start, but predictive endpoints will report model artifacts as unavailable.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
        => Task.CompletedTask;
}
