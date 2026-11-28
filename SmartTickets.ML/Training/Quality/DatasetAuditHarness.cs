using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.ML;
using SmartTickets.ML.Data.Models;
using SmartTickets.ML.Provenance;
using SmartTickets.ML.Training.Pipelines;
using SmartTickets.ML.Training.Trainers;
using SmartTickets.ML.Utilities;

namespace SmartTickets.ML.Training.Quality;

public sealed record DatasetAuditResult
{
    public string ModelName { get; init; } = string.Empty;
    public string DatasetSHA256 { get; init; } = string.Empty;
    public string TrainDatasetSHA256 { get; init; } = string.Empty;
    public string ValidationDatasetSHA256 { get; init; } = string.Empty;
    public string FinalTestDatasetSHA256 { get; init; } = string.Empty;
    public string TrainIdsSHA256 { get; init; } = string.Empty;
    public string ValidationIdsSHA256 { get; init; } = string.Empty;
    public string FinalTestIdsSHA256 { get; init; } = string.Empty;
    public string FeatureListSHA256 { get; init; } = string.Empty;
    public bool FeatureSafetyPass { get; init; }
    public bool LabelIntegrityPass { get; init; }
    public bool SplitPass { get; init; }
    public bool PointInTimePass { get; init; }
    public IReadOnlyList<string> ForbiddenFields { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
}

public static class DatasetAuditHarness
{
    public sealed record FeatureSchemaComparison
    {
        public bool Pass { get; init; }
        public string Result { get; init; } = "FAIL_WITH_EXACT_DIFF";
        public IReadOnlyList<string> Differences { get; init; } = Array.Empty<string>();
    }

    private static readonly string[] SatisfactionForbiddenFields =
    [
        "TicketId",
        "DateCreation",
        "SampleWeight",
        "DateFermeture",
        "DureeReelleMinutes",
        "CoutFinal",
        "Note",
        "CommentaireClient",
        "CommentaireAgent",
        "TempsAgentPrincipalMinutes"
    ];

    private static readonly string[] SlaForbiddenFields =
    [
        "TicketId",
        "DateCreation",
        "SampleWeight",
        "DateFermeture",
        "DureeReelleMinutes",
        "CoutFinal",
        "Note",
        "CommentaireClient",
        "CommentaireAgent",
        "TempsAgentPrincipalMinutes"
    ];

    public static FeatureSchemaComparison CompareFeatureSchema(
        IReadOnlyList<string> productionSchema,
        IReadOnlyList<string> artifactSchema,
        IReadOnlyList<string> metadataSchema,
        int expectedVersion)
    {
        ArgumentNullException.ThrowIfNull(productionSchema);
        ArgumentNullException.ThrowIfNull(artifactSchema);
        ArgumentNullException.ThrowIfNull(metadataSchema);

        var differences = new List<string>();
        if (expectedVersion <= 0)
        {
            differences.Add($"FeatureSchemaVersion must be positive; got {expectedVersion}.");
        }

        var production = CanonicalizeFeatureSchema(productionSchema);
        var artifact = CanonicalizeFeatureSchema(artifactSchema);
        var metadata = CanonicalizeFeatureSchema(metadataSchema);

        if (production.Count != artifact.Count || production.Count != metadata.Count)
        {
            differences.Add($"Schema cardinality mismatch: production={production.Count}, artifact={artifact.Count}, metadata={metadata.Count}.");
        }

        for (var i = 0; i < Math.Max(Math.Max(production.Count, artifact.Count), metadata.Count); i++)
        {
            var p = i < production.Count ? production[i] : string.Empty;
            var a = i < artifact.Count ? artifact[i] : string.Empty;
            var m = i < metadata.Count ? metadata[i] : string.Empty;

            if (!string.Equals(p, a, StringComparison.Ordinal))
            {
                differences.Add($"Artifact schema differs from production at index {i}: production='{p}', artifact='{a}'.");
            }

            if (!string.Equals(p, m, StringComparison.Ordinal))
            {
                differences.Add($"Metadata schema differs from production at index {i}: production='{p}', metadata='{m}'.");
            }
        }

        if (production.Count != metadata.Count || !production.SequenceEqual(metadata, StringComparer.Ordinal))
        {
            differences.Add("Production and metadata feature lists are not an exact match.");
        }

        var pass = differences.Count == 0;
        return new FeatureSchemaComparison
        {
            Pass = pass,
            Result = pass ? "EXACT_MATCH" : "FAIL_WITH_EXACT_DIFF",
            Differences = differences
        };
    }

    private static IReadOnlyList<string> CanonicalizeFeatureSchema(IEnumerable<string> schema)
    {
        var normalized = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var item in schema ?? Enumerable.Empty<string>())
        {
            var value = (item ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            var canonical = value.Split('.', 2)[0].Trim();
            if (string.IsNullOrWhiteSpace(canonical))
            {
                continue;
            }

            if (seen.Add(canonical))
            {
                normalized.Add(canonical);
            }
        }

        return normalized;
    }

    public sealed record PointInTimeAudit
    {
        public int CurrentTicketIncludedCount { get; init; }
        public int FutureTicketIncludedCount { get; init; }
        public int SameTimestampIncludedCount { get; init; }
        public int InvalidHistoricalSourceCount { get; init; }
        public int HistoricalFeatureValueMismatchCount { get; init; }
        public int ValidHistoricalSourceCount { get; init; }
        public bool Pass => CurrentTicketIncludedCount == 0
            && FutureTicketIncludedCount == 0
            && SameTimestampIncludedCount == 0
            && InvalidHistoricalSourceCount == 0
            && HistoricalFeatureValueMismatchCount == 0
            && ValidHistoricalSourceCount > 0;
    }

    public static PointInTimeAudit AuditPointInTimeSafety<T>(
            IReadOnlyList<T> rows,
            Func<T, DateTime> getDateCreation,
            Func<T, int> getTicketId,
            Func<T, DateTime?>? getDateOutcome = null)
        {
            // The previous heuristic double-loop implementation was removed because it incorrectly
            // inferred point-in-time safety from the mere existence of future/same-timestamp rows.
            // A correct PIT-proof must be produced by recomputing feature provenance using the
            // actual production path (SQL -> TrainingDataProvider -> FeatureBuilder -> IDataView)
            // and enumerating the exact historical rows that contributed to each feature value.
            //
            // This function is intentionally disabled to prevent accidental use of the old heuristic.
            throw new NotSupportedException("AuditPointInTimeSafety is removed. Use the production provenance APIs (TrainingDataProvider.ComputeSatisfactionFeatureProvenanceAsync / ComputeSlaRiskFeatureProvenanceAsync) to obtain feature-specific PIT proofs.");
        }

    public static DatasetAuditResult AuditSatisfactionData(MLContext mlContext, IDataView dataView)
    {
        ArgumentNullException.ThrowIfNull(mlContext);
        ArgumentNullException.ThrowIfNull(dataView);

        var rows = mlContext.Data.CreateEnumerable<SatisfactionData>(dataView, reuseRowObject: false)
            .OrderBy(r => r.DateCreation)
            .ThenBy(r => r.TicketId)
            .ToList();

        var featureList = SatisfactionPipeline.GetFeatureNames();
        var featureHash = SatisfactionPipeline.ComputeFeatureListHash();
        var split = ComputeThreeWaySplit(rows, 0.10d, 0.10d);
        var datasetHash = ComputeDatasetHash(rows);
        var trainHash = ComputeDatasetHash(split.Train);
        var validationHash = ComputeDatasetHash(split.Validation);
        var finalTestHash = ComputeDatasetHash(split.FinalTest);
        var trainIdsHash = ComputeIdsHash(split.Train.Select(r => r.TicketId));
        var validationIdsHash = ComputeIdsHash(split.Validation.Select(r => r.TicketId));
        var finalTestIdsHash = ComputeIdsHash(split.FinalTest.Select(r => r.TicketId));

        var forbidden = featureList.Where(name => SatisfactionForbiddenFields.Contains(name, StringComparer.OrdinalIgnoreCase)).ToList();
        var expectedSchema = SatisfactionPipeline.GetFeatureNames();
        var labelPass = rows.Count > 0 && rows.All(r => r.Note >= 1f && r.Note <= 5f);
        // Point-in-time provenance must be produced by the production path provenance APIs. The old heuristic has been removed.
                // Set PointInTimePass to false here so the caller MUST explicitly compute and inject a production-bound PIT proof.
                var warningList = featureHash.Length == 64 ? new List<string>() : new List<string> { "Feature list hash is not SHA-256 length." };
                warningList.Add("PIT audit removed from DatasetAuditHarness. Use TrainingDataProvider provenance APIs to generate per-feature PIT proofs.");

                return new DatasetAuditResult
                {
                    ModelName = "Satisfaction",
                    DatasetSHA256 = datasetHash,
                    TrainDatasetSHA256 = trainHash,
                    ValidationDatasetSHA256 = validationHash,
                    FinalTestDatasetSHA256 = finalTestHash,
                    TrainIdsSHA256 = trainIdsHash,
                    ValidationIdsSHA256 = validationIdsHash,
                    FinalTestIdsSHA256 = finalTestIdsHash,
                    FeatureListSHA256 = featureHash,
                    // Schema equality is certified independently from the live artifact and metadata.
                    FeatureSafetyPass = rows.Count > 0
                        && featureList.Count > 0
                        && forbidden.Count == 0
                        && featureList.All(name => !SatisfactionForbiddenFields.Contains(name, StringComparer.OrdinalIgnoreCase)),
                    LabelIntegrityPass = labelPass,
                    SplitPass = split.Train.Count + split.Validation.Count + split.FinalTest.Count == rows.Count
                        && split.Train.Intersect(split.Validation).Count() == 0
                        && split.Train.Intersect(split.FinalTest).Count() == 0
                        && split.Validation.Intersect(split.FinalTest).Count() == 0,
                    PointInTimePass = false,
                    ForbiddenFields = forbidden,
                    Warnings = warningList.ToArray()
                };
    }

    public static DatasetAuditResult AuditSlaRiskData(MLContext mlContext, IDataView dataView)
    {
        ArgumentNullException.ThrowIfNull(mlContext);
        ArgumentNullException.ThrowIfNull(dataView);

        var rows = mlContext.Data.CreateEnumerable<SlaRiskData>(dataView, reuseRowObject: false)
            .OrderBy(r => r.DateCreation)
            .ThenBy(r => r.TicketId)
            .ToList();

        var featureList = SlaRiskPipeline.GetFeatureNames();
        var featureHash = SlaRiskPipeline.ComputeFeatureListHash();
        var split = ComputeThreeWaySplit(rows, 0.10d, 0.10d);
        var datasetHash = ComputeDatasetHash(rows);
        var trainHash = ComputeDatasetHash(split.Train);
        var validationHash = ComputeDatasetHash(split.Validation);
        var finalTestHash = ComputeDatasetHash(split.FinalTest);
        var trainIdsHash = ComputeIdsHash(split.Train.Select(r => r.TicketId));
        var validationIdsHash = ComputeIdsHash(split.Validation.Select(r => r.TicketId));
        var finalTestIdsHash = ComputeIdsHash(split.FinalTest.Select(r => r.TicketId));

        var forbidden = featureList.Where(name => SlaForbiddenFields.Contains(name, StringComparer.OrdinalIgnoreCase)).ToList();
        var expectedSchema = SlaRiskPipeline.GetFeatureNames();
        var labelPass = rows.Count > 0;
        // Point-in-time provenance must be produced by the production path provenance APIs. The old heuristic has been removed.
                var warningList = featureHash.Length == 64 ? new List<string>() : new List<string> { "Feature list hash is not SHA-256 length." };
                warningList.Add("PIT audit removed from DatasetAuditHarness. Use TrainingDataProvider provenance APIs to generate per-feature PIT proofs.");

                return new DatasetAuditResult
                {
                    ModelName = "SlaRisk",
                    DatasetSHA256 = datasetHash,
                    TrainDatasetSHA256 = trainHash,
                    ValidationDatasetSHA256 = validationHash,
                    FinalTestDatasetSHA256 = finalTestHash,
                    TrainIdsSHA256 = trainIdsHash,
                    ValidationIdsSHA256 = validationIdsHash,
                    FinalTestIdsSHA256 = finalTestIdsHash,
                    FeatureListSHA256 = featureHash,
                    // Schema equality is certified independently from the live artifact and metadata.
                    FeatureSafetyPass = rows.Count > 0
                        && featureList.Count > 0
                        && forbidden.Count == 0
                        && featureList.All(name => !SlaForbiddenFields.Contains(name, StringComparer.OrdinalIgnoreCase)),
                    LabelIntegrityPass = labelPass,
                    SplitPass = split.Train.Count + split.Validation.Count + split.FinalTest.Count == rows.Count
                        && split.Train.Intersect(split.Validation).Count() == 0
                        && split.Train.Intersect(split.FinalTest).Count() == 0
                        && split.Validation.Intersect(split.FinalTest).Count() == 0,
                    PointInTimePass = false,
                    ForbiddenFields = forbidden,
                    Warnings = warningList.ToArray()
                };
    }

    private static ChronologicalSplitResult<T> ComputeThreeWaySplit<T>(List<T> rows, double validationFraction, double finalTestFraction)
    {
        return TrainingSplitHelper.ComputeChronologicalThreeWaySplit(rows, validationFraction, finalTestFraction);
    }

    private static string ComputeDatasetHash<T>(IEnumerable<T> rows)
    {
        if (typeof(T) == typeof(SatisfactionData))
        {
            return CanonicalDatasetHasher.ComputeSatisfactionSha256(rows.Cast<SatisfactionData>());
        }

        if (typeof(T) == typeof(SlaRiskData))
        {
            return CanonicalDatasetHasher.ComputeSlaRiskSha256(rows.Cast<SlaRiskData>());
        }

        throw new NotSupportedException($"No canonical dataset hash contract exists for {typeof(T).FullName}.");
    }

    private static string ComputeIdsHash(IEnumerable<int> ids)
        => CanonicalDatasetHasher.ComputeTicketIdsSha256(ids);

}
