using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Globalization;
using Microsoft.Extensions.Options;
using Microsoft.ML;
using Microsoft.ML.Trainers.FastTree;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Data.Models;

namespace SmartTickets.ML.Training.Pipelines;

/// <summary>
/// Pipeline d'entrainement pour la prediction de satisfaction client.
/// Algorithme : FastForest Regression.
/// Label : Note (1.0 - 5.0).
///
/// Pretraitement :
/// - MapValueToKey + OneHotEncoding pour CategorieId (faible cardinalite).
/// - OneHotHashEncoding pour CompanyId, AgentId, InterventionId (forte cardinalite).
/// - Concatenation en colonne "Features" avec les features numeriques.
/// - FastForest Regression.
///
/// Note : NormalizeMinMax n'est PAS applique car FastForest est insensible
/// a l'echelle des variables.
///
/// Features numeriques utilisees (sans Data Leakage) :
/// AgentRating, AgentTypeEncoded, NbCollaborateurs,
/// CoutEstime, CoutEstimeParMinute,
/// DureeEstimeeMinutes, PrixForfaitaire, SecteurEntreprise.
///
/// Filtre de donnees requis avant entrainement :
/// - Seuls les tickets avec une Note (1-5) sont utilisables.
/// - Les tickets sans note doivent etre exclus du dataset d'entrainement.
/// - Les features sont calculees uniquement depuis les informations disponibles avant la prediction.
/// </summary>
public class SatisfactionPipeline : ITrainingPipeline
{
    public static readonly string[] FinalFeatureNames =
    [
        "CategorieIdEncoded",
        nameof(SatisfactionData.Priorite),
        "CompanyIdEncoded",
        "InterventionIdEncoded",
        nameof(SatisfactionData.AgentVelocity),
        nameof(SatisfactionData.AgentOpenTickets),
        nameof(SatisfactionData.AgentAvgResolutionMin),
        nameof(SatisfactionData.AgentRating),
        nameof(SatisfactionData.AgentTypeEncoded),
        nameof(SatisfactionData.NbCollaborateurs),
        nameof(SatisfactionData.CoutEstime),
        nameof(SatisfactionData.CoutEstimeParMinute),
        nameof(SatisfactionData.DureeEstimeeMinutes),
        nameof(SatisfactionData.PrixForfaitaire),
        nameof(SatisfactionData.SecteurEntreprise),
        nameof(SatisfactionData.ClientNombreTicketsPrecedents),
        nameof(SatisfactionData.ClientHistoriqueNoteMoyenne),
        nameof(SatisfactionData.ClientHistoriqueDisponible),
        nameof(SatisfactionData.AgentNombreTicketsPrecedents),
        nameof(SatisfactionData.AgentHistoriqueNoteMoyenne),
        nameof(SatisfactionData.AgentHistoriqueDisponible),
        nameof(SatisfactionData.CategorieNombreTicketsPrecedents),
        nameof(SatisfactionData.CategorieHistoriqueNoteMoyenne),
        nameof(SatisfactionData.CategorieHistoriqueDisponible)
    ];

    private readonly IOptions<MlOptions> _options;
    private readonly string _modelFileName;
    private readonly IReadOnlySet<string> _excludedFeatures;

    public SatisfactionPipeline(
        IOptions<MlOptions> options,
        string? modelFileName = null,
        IEnumerable<string>? excludedFeatures = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _modelFileName = string.IsNullOrWhiteSpace(modelFileName) ? "model.zip" : Path.GetFileName(modelFileName);
        _excludedFeatures = excludedFeatures is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : excludedFeatures.ToHashSet(StringComparer.Ordinal);
    }

    public static IReadOnlyList<string> GetFeatureNames() => FinalFeatureNames;

    public static string ComputeFeatureListHash()
    {
        var payload = string.Join("|", FinalFeatureNames.Select(x => x ?? string.Empty));
        using var sha = SHA256.Create();
        var bytes = Encoding.UTF8.GetBytes(payload);
        var hash = sha.ComputeHash(bytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    /// <inheritdoc />
    public string ModelName => "Satisfaction";

    /// <inheritdoc />
    public MlTaskType TaskType => MlTaskType.Regression;

    /// <inheritdoc />
    public string AlgorithmName => "FastForest Regression";

    /// <inheritdoc />
    public string LabelColumnName => "Label";

    /// <inheritdoc />
    public string FeatureColumnName => "Features";

    /// <inheritdoc />
    public Type InputType => typeof(SatisfactionData);

    /// <inheritdoc />
    public string ModelFileName => _modelFileName;

    /// <inheritdoc />
    public string? ChronologicalSortColumnName => nameof(SatisfactionData.DateCreation);

    /// <inheritdoc />
    public IEstimator<ITransformer> BuildPipeline(MLContext mlContext)
    {
        IEstimator<ITransformer> pipeline = mlContext.Transforms.Conversion.MapValueToKey(
                outputColumnName: "CategorieIdKey",
                inputColumnName: nameof(SatisfactionData.CategorieId))
            .Append(mlContext.Transforms.Categorical.OneHotEncoding(
                outputColumnName: "CategorieIdEncoded",
                inputColumnName: "CategorieIdKey",
                outputKind: Microsoft.ML.Transforms.OneHotEncodingEstimator.OutputKind.Indicator))
            .Append(mlContext.Transforms.Categorical.OneHotEncoding(
                outputColumnName: nameof(SatisfactionData.AgentTypeEncoded),
                inputColumnName: nameof(SatisfactionData.AgentTypeEncoded),
                outputKind: Microsoft.ML.Transforms.OneHotEncodingEstimator.OutputKind.Indicator))
            .Append(mlContext.Transforms.Conversion.MapValueToKey(
                            outputColumnName: "CompanyIdKey",
                            inputColumnName: nameof(SatisfactionData.CompanyId)))
                        .Append(mlContext.Transforms.Categorical.OneHotEncoding(
                            outputColumnName: "CompanyIdEncoded",
                            inputColumnName: "CompanyIdKey",
                            outputKind: Microsoft.ML.Transforms.OneHotEncodingEstimator.OutputKind.Indicator))
                        .Append(mlContext.Transforms.Conversion.MapValueToKey(
                            outputColumnName: "InterventionIdKey",
                            inputColumnName: nameof(SatisfactionData.InterventionId)))
                        .Append(mlContext.Transforms.Categorical.OneHotEncoding(
                            outputColumnName: "InterventionIdEncoded",
                            inputColumnName: "InterventionIdKey",
                            outputKind: Microsoft.ML.Transforms.OneHotEncodingEstimator.OutputKind.Indicator))
                        .Append(mlContext.Transforms.Categorical.OneHotEncoding(
                            outputColumnName: nameof(SatisfactionData.SecteurEntreprise),
                            inputColumnName: nameof(SatisfactionData.SecteurEntreprise),
                            outputKind: Microsoft.ML.Transforms.OneHotEncodingEstimator.OutputKind.Indicator));

        var featureNames = FinalFeatureNames
            .Where(name => !_excludedFeatures.Contains(name))
            .ToArray();
        pipeline = pipeline.Append(mlContext.Transforms.Concatenate(FeatureColumnName, featureNames));

        var hyperparams = _options.Value.Satisfaction.Hyperparameters;

        var numberOfTrees = GetInt(hyperparams, "numberOfTrees", 500);
        var numberOfLeaves = GetInt(hyperparams, "numberOfLeaves", 32);
        var minimumExampleCountPerLeaf = GetInt(hyperparams, "minimumExampleCountPerLeaf", 55);
        var seed = GetInt(hyperparams, "seed", 42);

        var trainerOptions = new FastForestRegressionTrainer.Options
        {
            LabelColumnName = LabelColumnName,
            FeatureColumnName = FeatureColumnName,
            NumberOfTrees = numberOfTrees,
            NumberOfLeaves = numberOfLeaves,
            MinimumExampleCountPerLeaf = minimumExampleCountPerLeaf,
            Seed = seed
        };

        pipeline = pipeline.Append(mlContext.Regression.Trainers.FastForest(trainerOptions));

        return pipeline;
    }

    private static int GetInt(Dictionary<string, object> dict, string key, int defaultValue)
    {
        if (!dict.TryGetValue(key, out var val) || val == null)
            return defaultValue;

        // handle JsonElement numbers and strings
        if (val is JsonElement je)
        {
            if (je.ValueKind == JsonValueKind.Number && je.TryGetInt32(out var iv)) return iv;
            if (je.ValueKind == JsonValueKind.String && int.TryParse(je.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out iv)) return iv;
        }

        if (val is string s && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)) return parsed;

        try
        {
            return Convert.ToInt32(val, CultureInfo.InvariantCulture);
        }
        catch
        {
            return defaultValue;
        }
    }

}
