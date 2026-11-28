namespace SmartTickets.ML.Exceptions;

/// <summary>
/// Exception levée lorsqu'un modèle ML est chargé avec un schéma de features
/// incompatible avec la version actuelle attendue.
/// </summary>
public class MlFeatureSchemaMismatchException : Exception
{
    public string ModelName { get; }
    public int ActualFeatureSchemaVersion { get; }
    public int ExpectedFeatureSchemaVersion { get; }
    public string ModelPath { get; }
    public string? ActualModelInputContractHash { get; }
    public string? ExpectedModelInputContractHash { get; }

    public MlFeatureSchemaMismatchException(
        string modelName,
        int actualFeatureSchemaVersion,
        int expectedFeatureSchemaVersion,
        string modelPath,
        string? actualModelInputContractHash = null,
        string? expectedModelInputContractHash = null)
        : base($"Feature input contract mismatch for model '{modelName}'. " +
               $"Actual schema version {actualFeatureSchemaVersion} (hash '{actualModelInputContractHash ?? "NOT_PROVIDED"}') " +
               $"does not match expected version {expectedFeatureSchemaVersion} (hash '{expectedModelInputContractHash ?? "NOT_REQUIRED"}'). " +
               $"Model path: {modelPath}.")
    {
        ModelName = modelName;
        ActualFeatureSchemaVersion = actualFeatureSchemaVersion;
        ExpectedFeatureSchemaVersion = expectedFeatureSchemaVersion;
        ModelPath = modelPath;
        ActualModelInputContractHash = actualModelInputContractHash;
        ExpectedModelInputContractHash = expectedModelInputContractHash;
    }
}
