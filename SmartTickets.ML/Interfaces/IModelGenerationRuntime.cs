using Microsoft.ML;
using SmartTickets.ML.Configuration;

namespace SmartTickets.ML.Interfaces;

public interface IModelGenerationRuntime
{
    Task InitializeAsync(CancellationToken cancellationToken = default);

    Task<IDisposable> AcquireModelUpdateLockAsync(
        string modelName,
        CancellationToken cancellationToken = default);

    Task<IPreparedModelGeneration> PrepareCandidateAsync(
        string modelName,
        string modelPath,
        CancellationToken cancellationToken = default);

    void ActivateCandidate(IPreparedModelGeneration candidate);

    ModelPredictionResult<TPrediction> Predict<TInput, TPrediction>(
        string modelName,
        TInput input)
        where TInput : class
        where TPrediction : class, new();

    ModelMetadata? GetMetadata(string modelName);

    bool IsModelAvailable(string modelName);

    Task<ITransformer> GetModelAsync(string modelName);

    void RecordInference(string modelName, bool fromCache, double durationMs);
}

public interface IPreparedModelGeneration : IDisposable
{
    string ModelName { get; }
}

public sealed record ModelPredictionResult<TPrediction>(
    TPrediction Prediction,
    ModelMetadata Metadata,
    string GenerationId)
    where TPrediction : class;
