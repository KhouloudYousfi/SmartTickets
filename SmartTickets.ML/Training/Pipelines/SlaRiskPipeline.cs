using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Microsoft.ML;
using Microsoft.ML.Trainers.FastTree;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Data.Models;

namespace SmartTickets.ML.Training.Pipelines;

/// <summary>
/// Pipeline d'entrainement pour la prediction du risque de depassement SLA.
/// Algorithme : FastForest Binary Classification.
/// Label : SlaDepasse (bool, true si le SLA a ete depasse).
///
/// Pretraitement :
/// - MapValueToKey + OneHotEncoding pour CategorieId (faible cardinalite).
/// - OneHotHashEncoding pour CompanyId, AgentId, InterventionId (forte cardinalite).
/// - Concatenation en colonne "Features" (inclut la feature "Priorite").
/// - FastForest Binary Classification trainer. The certified artifact also applies
///   its persisted Platt calibrator; generic training does not reproduce OOF calibration.
///
/// Note sur la calibration :
/// The certified model artifact contains a Platt calibrator fitted from persisted OOF
/// scores. This pipeline builds only the FastForest trainer stage; it does not certify
/// the separate OOF calibration and must not be promoted on its own.
///
/// Note sur le label :
/// Le label officiel est calcule sur le temps ecoule reel :
/// elapsedHours = DateFermeture - DateCreation ;
/// SlaDepasse = dureeReelleMinutes > MaxHeuresTraitementTicket * 60.
/// Cette regle doit etre unique et reutilisee dans le provider, le debug et les audits.
/// </summary>
public class SlaRiskPipeline : ITrainingPipeline
{
    private readonly string[] _featureNames;

    public static readonly string[] FinalFeatureNames =
    [
        "CategorieIdEncoded",
        nameof(SlaRiskData.Priorite),
        "CompanyIdEncoded",
        "InterventionIdEncoded",
        nameof(SlaRiskData.JourSemaineSin),
        nameof(SlaRiskData.JourSemaineCos),
        nameof(SlaRiskData.MoisSin),
        nameof(SlaRiskData.MoisCos),
        nameof(SlaRiskData.HeureSin),
        nameof(SlaRiskData.HeureCos),
        nameof(SlaRiskData.AgentVelocity),
        nameof(SlaRiskData.AgentOpenTickets),
        nameof(SlaRiskData.AgentAvgResolutionMin),
        nameof(SlaRiskData.AgentExperience),
        nameof(SlaRiskData.CollaborateursVelocity),
        nameof(SlaRiskData.CollaborateursAvgResolutionMin),
        nameof(SlaRiskData.CollaborateursOpenTickets),
        nameof(SlaRiskData.CollaborateursExperience),
        nameof(SlaRiskData.NbCollaborateurs),
        nameof(SlaRiskData.AgeMinutes),
        nameof(SlaRiskData.ElapsedSlaRatio),
        nameof(SlaRiskData.RemainingSlaMinutes),
        nameof(SlaRiskData.MaxHeuresTraitementTicket)
    ];

    private readonly IOptions<MlOptions> _options;

    public SlaRiskPipeline(IOptions<MlOptions> options)
        : this(options, FinalFeatureNames)
    {
    }

    private SlaRiskPipeline(IOptions<MlOptions> options, IReadOnlyCollection<string> featureNames)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        ArgumentNullException.ThrowIfNull(featureNames);
        _featureNames = featureNames.ToArray();
        SlaRiskDatasetContract.EnsureAllowedFeatureNames(_featureNames);
        var unknown = _featureNames.FirstOrDefault(name =>
            !FinalFeatureNames.Contains(name, StringComparer.OrdinalIgnoreCase));
        if (_featureNames.Length == 0 || unknown is not null)
        {
            throw new ArgumentException(
                unknown is null
                    ? "At least one canonical SlaRisk feature must be selected."
                    : $"Feature '{unknown}' is not part of the canonical SlaRisk feature contract.",
                nameof(featureNames));
        }
    }

    public static SlaRiskPipeline CreateFeatureAblationPipeline(
        IOptions<MlOptions> options,
        IReadOnlyCollection<string> featureNames)
        => new(options, featureNames);

    public static IReadOnlyList<string> GetFeatureNames() => FinalFeatureNames;
    public IReadOnlyList<string> SelectedFeatureNames => _featureNames;

    public static IReadOnlyList<string> GetModelInputContractDescriptors()
    {
        var descriptors = new List<string>
        {
            "contract=SlaRiskModelInputContract:v1",
            $"task={MlTaskType.BinaryClassification}",
            "featureColumn=Features"
        };

        foreach (var featureName in FinalFeatureNames)
        {
            var categoricalSource = featureName switch
            {
                "CategorieIdEncoded" => nameof(SlaRiskData.CategorieId),
                "CompanyIdEncoded" => nameof(SlaRiskData.CompanyId),
                "InterventionIdEncoded" => nameof(SlaRiskData.InterventionId),
                _ => null
            };

            if (categoricalSource is not null)
            {
                var sourceProperty = typeof(SlaRiskData).GetProperty(categoricalSource)
                    ?? throw new InvalidOperationException($"Missing source property '{categoricalSource}'.");
                descriptors.Add(
                    $"feature={featureName}|order={Array.IndexOf(FinalFeatureNames, featureName)}" +
                    $"|outputType=Vector<Single>|role=CategoricalIndicator" +
                    $"|source={categoricalSource}|sourceType={sourceProperty.PropertyType.FullName}" +
                    "|transform=MapValueToKey>OneHotEncoding:Indicator");
                continue;
            }

            var property = typeof(SlaRiskData).GetProperty(featureName)
                ?? throw new InvalidOperationException($"Missing feature property '{featureName}'.");
            descriptors.Add(
                $"feature={featureName}|order={Array.IndexOf(FinalFeatureNames, featureName)}" +
                $"|outputType={property.PropertyType.FullName}|role=Numeric" +
                $"|source={featureName}|sourceType={property.PropertyType.FullName}|transform=Identity");
        }

        return descriptors;
    }

    public static string ComputeFeatureListHash()
    {
        var payload = string.Join("|", FinalFeatureNames.Select(x => x ?? string.Empty));
        using var sha = SHA256.Create();
        var bytes = Encoding.UTF8.GetBytes(payload);
        var hash = sha.ComputeHash(bytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    /// <inheritdoc />
    public string ModelName => "SlaRisk";

    /// <inheritdoc />
    public MlTaskType TaskType => MlTaskType.BinaryClassification;

    /// <inheritdoc />
    public string AlgorithmName => "FastForest Binary Classification + PlattCalibrator";

    /// <inheritdoc />
    public string LabelColumnName => "Label";

    /// <inheritdoc />
    public string FeatureColumnName => "Features";

    /// <inheritdoc />
    public Type InputType => typeof(SlaRiskData);

    /// <inheritdoc />
    public string ModelFileName => "model.zip";

    /// <inheritdoc />
    public string? ChronologicalSortColumnName => nameof(SlaRiskData.DateCreation);

    /// <inheritdoc />
    public IEstimator<ITransformer> BuildPipeline(MLContext mlContext)
    {
        SlaRiskDatasetContract.EnsureAllowedFeatureNames(FinalFeatureNames);
        SlaRiskDatasetContract.EnsureCompleteProvenance(FinalFeatureNames);

        IEstimator<ITransformer> pipeline = mlContext.Transforms.Conversion.MapValueToKey(
                outputColumnName: "CategorieIdKey",
                inputColumnName: nameof(SlaRiskData.CategorieId))
            .Append(mlContext.Transforms.Categorical.OneHotEncoding(
                outputColumnName: "CategorieIdEncoded",
                inputColumnName: "CategorieIdKey",
                outputKind: Microsoft.ML.Transforms.OneHotEncodingEstimator.OutputKind.Indicator))
            .Append(mlContext.Transforms.Conversion.MapValueToKey(
                outputColumnName: "CompanyIdKey",
                inputColumnName: nameof(SlaRiskData.CompanyId)))
            .Append(mlContext.Transforms.Categorical.OneHotEncoding(
                outputColumnName: "CompanyIdEncoded",
                inputColumnName: "CompanyIdKey",
                outputKind: Microsoft.ML.Transforms.OneHotEncodingEstimator.OutputKind.Indicator))
            .Append(mlContext.Transforms.Conversion.MapValueToKey(
                outputColumnName: "InterventionIdKey",
                inputColumnName: nameof(SlaRiskData.InterventionId)))
            .Append(mlContext.Transforms.Categorical.OneHotEncoding(
                outputColumnName: "InterventionIdEncoded",
                inputColumnName: "InterventionIdKey",
                outputKind: Microsoft.ML.Transforms.OneHotEncodingEstimator.OutputKind.Indicator));

        pipeline = pipeline.Append(mlContext.Transforms.Concatenate(FeatureColumnName, _featureNames));

        var hyperparams = _options.Value.SlaRisk.Hyperparameters;

        var numberOfLeaves = GetInt(hyperparams, "numberOfLeaves", 32);
        var numberOfTrees = GetInt(hyperparams, "numberOfTrees", 100);
        var minimumExampleCountPerLeaf = GetInt(hyperparams, "minimumExampleCountPerLeaf", 20);
        var trainerOptions = new FastForestBinaryTrainer.Options
        {
            LabelColumnName = LabelColumnName,
            FeatureColumnName = FeatureColumnName,
            ExampleWeightColumnName = nameof(SlaRiskData.SampleWeight),
            NumberOfLeaves = numberOfLeaves,
            NumberOfTrees = numberOfTrees,
            MinimumExampleCountPerLeaf = minimumExampleCountPerLeaf,
            FeatureFraction = GetDouble(hyperparams, "featureFraction", 1.0),
            Seed = GetInt(hyperparams, "seed", 42)
        };
        pipeline = pipeline.Append(mlContext.BinaryClassification.Trainers.FastForest(trainerOptions));

        return pipeline;
    }

    private static int GetInt(Dictionary<string, object> dict, string key, int defaultValue)
    {
        if (dict.TryGetValue(key, out var val))
        {
            if (val is JsonElement je && je.ValueKind == JsonValueKind.Number) return je.GetInt32();
            return Convert.ToInt32(val);
        }
        return defaultValue;
    }

    private static double GetDouble(Dictionary<string, object> dict, string key, double defaultValue)
    {
        if (!dict.TryGetValue(key, out var value))
            return defaultValue;

        if (value is JsonElement element && element.ValueKind == JsonValueKind.Number)
            return element.GetDouble();

        return Convert.ToDouble(value, CultureInfo.InvariantCulture);
    }
}
