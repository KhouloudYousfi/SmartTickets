using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.ML;
using SmartTickets.ML.Configuration;

namespace SmartTickets.ML.Training.Quality;

/// <summary>
/// Service générique de contrôle qualitatif d'un dataset avant entraînement.
/// Analyse le ratio de lignes dupliquées, les valeurs nulles par colonne et
/// la déséquilibre de classe sur la colonne label binaire si elle est présente.
/// </summary>
public sealed class DatasetQualityService : IDatasetQualityService
{
    private static readonly JsonSerializerOptions FingerprintJsonOptions = new()
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };
    private readonly MLContext _mlContext;
    private readonly ILogger<DatasetQualityService> _logger;
    private readonly MlOptions _options;

    public DatasetQualityService(
        MLContext mlContext,
        ILogger<DatasetQualityService> logger,
        IOptions<MlOptions>? options = null)
    {
        _mlContext = mlContext ?? throw new ArgumentNullException(nameof(mlContext));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _options = options?.Value ?? new MlOptions();
    }

    /// <inheritdoc />
    public async Task<DatasetQualityReport> AnalyzeAsync(
        IDataView dataView,
        string modelName,
        Type inputType,
        string? labelColumnName = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dataView);
        ArgumentNullException.ThrowIfNull(inputType);

        cancellationToken.ThrowIfCancellationRequested();

        var rowCount = CountRows(dataView);
        if (rowCount == 0)
        {
            return new DatasetQualityReport
            {
                ModelName = modelName,
                SampleCount = 0,
                DuplicateRatio = 0.0,
                Warnings = new List<string>(),
                BlockingIssues = new List<string> { "Dataset vide : aucune ligne disponible pour l'entrainement." },
                DatasetFingerprint = ComputeFingerprint(Array.Empty<string>())
            };
        }

        var rows = await Task.Run(() => MaterializeRows(_mlContext, dataView, inputType), cancellationToken)
            .ConfigureAwait(false);

        var properties = inputType
            .GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(p => p.GetIndexParameters().Length == 0)
            .ToArray();

        var nullRatios = properties
            .ToDictionary(p => p.Name, _ => 0.0d, StringComparer.OrdinalIgnoreCase);

        var nonUniqueCount = 0;
        var serializedRows = new HashSet<string>(StringComparer.Ordinal);
        var serializedRowValues = new List<string>(rows.Count);
        var labelProperty = ResolveLabelProperty(inputType, labelColumnName);
        var positiveLabels = 0L;

        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var serialized = JsonSerializer.Serialize(row, FingerprintJsonOptions);
            serializedRowValues.Add(serialized);
            if (!serializedRows.Add(serialized))
            {
                nonUniqueCount++;
            }

            foreach (var property in properties)
            {
                var value = property.GetValue(row);
                var isMissing = IsMissingValue(value);
                if (isMissing)
                {
                    nullRatios[property.Name] += 1.0d;
                }
            }

            if (labelProperty is not null)
            {
                var labelValue = labelProperty.GetValue(row);
                if (IsPositiveLabel(labelValue))
                {
                    positiveLabels++;
                }
            }
        }

        var duplicateRatio = nonUniqueCount / (double)rowCount;
        foreach (var key in nullRatios.Keys.ToArray())
        {
            nullRatios[key] = nullRatios[key] / rowCount;
        }

        var warnings = new List<string>();
        var blockingIssues = new List<string>();

        if (rowCount < _options.MinTrainingSamples)
        {
            blockingIssues.Add(
                $"Dataset trop petit : {rowCount} lignes, minimum requis : {_options.MinTrainingSamples}.");
        }

        if (duplicateRatio > 0.02d)
        {
            var message = $"Dataset fortement duplique : ratio de lignes identiques = {duplicateRatio:P2}.";
            if (duplicateRatio > 0.10d)
                blockingIssues.Add(message + " Seuil bloquant dépassé (10 %).");
            else
                warnings.Add(message);
        }

        foreach (var kvp in nullRatios.OrderByDescending(k => k.Value))
        {
            if (kvp.Value > 0.30d)
            {
                blockingIssues.Add($"Colonne '{kvp.Key}' presente trop de valeurs manquantes ({kvp.Value:P2}).");
            }
            else if (kvp.Value > 0.10d)
            {
                warnings.Add($"Colonne '{kvp.Key}' contient des valeurs manquantes ({kvp.Value:P2}).");
            }
        }

        double? positiveLabelRatio = null;
        if (labelProperty is not null && rowCount > 0)
        {
            positiveLabelRatio = positiveLabels / (double)rowCount;

            if (positiveLabelRatio == 0.0d || positiveLabelRatio == 1.0d)
            {
                blockingIssues.Add($"Colonne label '{labelProperty.Name}' est complètement déséquilibrée ({positiveLabelRatio:P2} positives). Le modèle ne peut pas être entraîné de façon fiable.");
            }
            else if (positiveLabels < _options.MinimumPositiveCount)
            {
                blockingIssues.Add(
                    $"Colonne label '{labelProperty.Name}' ne contient que {positiveLabels} exemples positifs (minimum requis : {_options.MinimumPositiveCount}). Le modèle ne peut pas apprendre un signal fiable — entraînement bloqué.");
            }
            else if (positiveLabelRatio < 0.05d || positiveLabelRatio > 0.95d)
            {
                warnings.Add($"Colonne label '{labelProperty.Name}' est très déséquilibrée ({positiveLabelRatio:P2} positives). Le poids d'échantillon sera critique.");
            }
        }

        // Calcul des statistiques des features numériques (percentiles, mean, std, min, max)
        var featureStats = new Dictionary<string, FeatureStatisticsEntry>(StringComparer.OrdinalIgnoreCase);

        foreach (var property in properties)
        {
            var propType = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            // Detecter les types numériques communs
            var isNumeric = propType == typeof(byte) || propType == typeof(sbyte) ||
                            propType == typeof(short) || propType == typeof(ushort) ||
                            propType == typeof(int) || propType == typeof(uint) ||
                            propType == typeof(long) || propType == typeof(ulong) ||
                            propType == typeof(float) || propType == typeof(double) ||
                            propType == typeof(decimal);

            if (!isNumeric)
                continue;

            var values = new List<double>();
            foreach (var row in rows)
            {
                var val = property.GetValue(row);
                if (IsMissingValue(val))
                    continue;

                try
                {
                    // Convertir en double de facon safe
                    var dbl = Convert.ToDouble(val);
                    if (double.IsNaN(dbl) || double.IsInfinity(dbl))
                    {
                        blockingIssues.Add($"Feature '{property.Name}' contient une valeur non finie (NaN/Infinity).");
                        continue;
                    }

                    values.Add(dbl);
                }
                catch
                {
                    // ignorer les conversions impossibles
                }
            }

            if (values.Count == 0)
                continue;

            values.Sort();
            var count = values.Count;
            var mean = values.Average();
            var median = Percentile(values, 50);
            var std = Math.Sqrt(values.Average(v => (v - mean) * (v - mean)));
            var min = values.First();
            var max = values.Last();

            var p5 = Percentile(values, 5);
            var p25 = Percentile(values, 25);
            var p50 = median;
            var p75 = Percentile(values, 75);
            var p95 = Percentile(values, 95);

            featureStats[property.Name] = new FeatureStatisticsEntry
            {
                Count = count,
                Mean = mean,
                Median = median,
                Std = std,
                Min = min,
                Max = max,
                P5 = p5,
                P25 = p25,
                P50 = p50,
                P75 = p75,
                P95 = p95
            };
        }

        // Detecter valeurs extremes en se basant sur P95 vs Max (regle simple)
        foreach (var kvp in featureStats)
        {
            var s = kvp.Value;
            if (s.P95 > 0 && s.Max > s.P95 * 3)
            {
                warnings.Add(
                    $"Feature '{kvp.Key}' presente des valeurs extremes : Max={s.Max:F1} vs P95={s.P95:F1} (x{s.Max / s.P95:F1}). Envisager winsorizing ou transformation log avant entrainement.");
            }
        }

        var report = new DatasetQualityReport
        {
            ModelName = modelName,
            SampleCount = rowCount,
            DuplicateRatio = duplicateRatio,
            NullRatiosByColumn = nullRatios,
            PositiveLabelRatio = positiveLabelRatio,
            Warnings = warnings,
            BlockingIssues = blockingIssues,
            FeatureStatistics = featureStats,
            DatasetFingerprint = ComputeFingerprint(serializedRowValues)
        };

        _logger.LogInformation(
            "Rapport de qualité dataset pour {ModelName} : {SampleCount} lignes, duplicatas={DuplicateRatio:P2}, warnings={WarningCount}, blocages={BlockingCount}",
            modelName,
            rowCount,
            duplicateRatio,
            warnings.Count,
            blockingIssues.Count);

        if (blockingIssues.Count > 0)
        {
            _logger.LogWarning(
                "Blocage de qualité dataset pour {ModelName} : {Issues}",
                modelName,
                string.Join(" | ", blockingIssues));
        }

        return report;
    }

    private static string ComputeFingerprint(IReadOnlyList<string> serializedRows)
    {
        using var sha256 = SHA256.Create();
        var payload = string.Join("\n", serializedRows);
        return Convert.ToHexString(sha256.ComputeHash(System.Text.Encoding.UTF8.GetBytes(payload)));
    }

    private static PropertyInfo? ResolveLabelProperty(Type inputType, string? columnName)
    {
        if (string.IsNullOrWhiteSpace(columnName))
        {
            return null;
        }

        var properties = inputType.GetProperties(BindingFlags.Instance | BindingFlags.Public);

        var byExactName = properties.FirstOrDefault(p => string.Equals(p.Name, columnName, StringComparison.OrdinalIgnoreCase));
        if (byExactName is not null)
        {
            return byExactName;
        }

        return properties.FirstOrDefault(p =>
            p.Name.Contains("Label", StringComparison.OrdinalIgnoreCase) ||
            p.Name.Contains("SlaDepasse", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsPositiveLabel(object? value)
    {
        return value switch
        {
            bool boolValue => boolValue,
            byte byteValue => byteValue > 0,
            sbyte sbyteValue => sbyteValue > 0,
            short shortValue => shortValue > 0,
            ushort ushortValue => ushortValue > 0,
            int intValue => intValue > 0,
            uint uintValue => uintValue > 0,
            long longValue => longValue > 0,
            ulong ulongValue => ulongValue > 0,
            float floatValue => floatValue > 0f,
            double doubleValue => doubleValue > 0d,
            decimal decimalValue => decimalValue > 0m,
            string stringValue when bool.TryParse(stringValue, out var parsedBool) => parsedBool,
            string stringValue when double.TryParse(stringValue, out var parsedDouble) => parsedDouble > 0d,
            _ => false
        };
    }

    private static bool IsMissingValue(object? value)
    {
        return value switch
        {
            null => true,
            string stringValue => string.IsNullOrWhiteSpace(stringValue),
            float floatValue => float.IsNaN(floatValue),
            double doubleValue => double.IsNaN(doubleValue),
            _ => false
        };
    }

    private static long CountRows(IDataView dataView)
    {
        long count = 0;
        using var cursor = dataView.GetRowCursor(dataView.Schema);
        while (cursor.MoveNext())
        {
            count++;
        }

        return count;
    }

    private static List<object> MaterializeRows(MLContext mlContext, IDataView dataView, Type inputType)
    {
        var method = typeof(DatasetQualityService)
            .GetMethod(nameof(MaterializeRowsGeneric), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(inputType);

        return (List<object>)method.Invoke(null, new object?[] { mlContext, dataView })!;
    }

    private static List<object> MaterializeRowsGeneric<T>(MLContext mlContext, IDataView dataView)
        where T : class, new()
    {
        return mlContext.Data
            .CreateEnumerable<T>(dataView, reuseRowObject: false)
            .Cast<object>()
            .ToList();
    }

    /// <summary>
    /// Calcul d'un percentile (p en [0,100]) sur une liste triée de valeurs non vides.
    /// Interpolation linéaire entre voisins si nécessaire.
    /// </summary>
    private static double Percentile(List<double> sortedValues, double p)
    {
        if (sortedValues == null || sortedValues.Count == 0)
            throw new ArgumentException("sortedValues must contain at least one element", nameof(sortedValues));

        if (p <= 0) return sortedValues.First();
        if (p >= 100) return sortedValues.Last();

        var rank = (p / 100.0) * (sortedValues.Count - 1);
        var lower = (int)Math.Floor(rank);
        var upper = (int)Math.Ceiling(rank);
        if (lower == upper) return sortedValues[lower];
        var weight = rank - lower;
        return sortedValues[lower] * (1 - weight) + sortedValues[upper] * weight;
    }
}
