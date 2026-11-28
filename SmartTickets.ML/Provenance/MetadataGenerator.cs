using System.Security.Cryptography;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Data.Models;
using SmartTickets.ML.Training.Pipelines;
using SmartTickets.ML.Training;
using SmartTickets.ML.Utilities;

namespace SmartTickets.ML.Provenance;

public sealed record TrainingSourceSnapshotIntegrityResult
{
    public required string Path { get; init; }
    public required string Sha256 { get; init; }
    public required DateTimeOffset TimestampUtc { get; init; }
    public required string GitHead { get; init; }
    public required string GitBranch { get; init; }
    public required bool WorktreeDirty { get; init; }
    public required string IntegrityStatus { get; init; }
    public required string SourceParityStatus { get; init; }
    public required int ReleaseRelevantFileCount { get; init; }
    public required string SourceFilesSha256 { get; init; }
}

/// <summary>
/// Canonicalization and metadata generator used by production artifact save path.
/// Implements OPTION_B_CANONICAL_JSON_EXCLUDING_METADATA_SHA256 canonicalization.
/// Provides a round-trip generator that writes metadata with an assigned MetadataSHA256
/// and then re-reads and verifies the canonical hash matches the recorded value.
/// </summary>
public static class MetadataGenerator
{
    public const string TrainingSourceSnapshotMismatchCode = "TRAINING_SOURCE_SNAPSHOT_MISMATCH";
    public const string TrainingSourceFileParityMismatchCode = "TRAINING_SOURCE_FILE_PARITY_MISMATCH";

    private static readonly string[] SlaRiskReleaseRelevantSourcePaths =
    [
        "SmartTickets.ML/Training/Pipelines/SlaRiskPipeline.cs",
        "SmartTickets.ML/Training/Pipelines/ITrainingPipeline.cs",
        "SmartTickets.ML/Utilities/FeatureSchemaVersioning.cs",
        "SmartTickets.ML/Configuration/ModelMetadata.cs",
        "SmartTickets.ML/Provenance/MetadataGenerator.cs",
        "SmartTickets.ML/Provenance/IMetadataGenerator.cs",
        "SmartTickets.ML/Provenance/MetadataGeneratorAdapter.cs",
        "SmartTickets.ML/Caching/ModelProvider.cs",
        "SmartTickets.ML/Exceptions/MlFeatureSchemaMismatchException.cs",
        "SmartTickets.ML/Utilities/CurrentModelArtifactLocator.cs",
        "SmartTickets.ML/Configuration/MlOptions.cs",
        "SmartTickets.ML/Data/Models/SlaRiskData.cs",
        "SmartTickets.ML/Training/TrainingRunContracts.cs",
        "SmartTickets.ML/Training/Trainers/TrainerService.cs",
        "SmartTickets.ML/Training/Trainers/ITrainerService.cs",
        "SmartTickets.ML/Features/SlaRiskFeatureBuilder.cs",
        "SmartTickets.ML/Utilities/FeatureCalculator.cs",
        "SmartTickets.ML/Utilities/AgentMetricsCalculator.cs",
        "SmartTickets.ML/Training/SlaRiskDatasetContract.cs",
        "SmartTickets.ML/Training/Trainers/TrainingSplitHelper.cs",
        "SmartTickets.ML/Interfaces/IFeatureBuilder.cs",
        "SmartTickets.ML/Interfaces/IAgentMetricsProvider.cs",
        "SmartTickets.ML/Interfaces/ICollaboratorMetricsProvider.cs",
        "SmartTickets.ML/Interfaces/IModelProvider.cs",
        "SmartTickets.ML/Hosting/ITrainingDataProvider.cs",
        "SmartTickets.ML/DependencyInjection/ServiceCollectionExtensions.cs",
        "SmartTickets.ML/Services/SlaPredictionService.cs",
        "SmartTickets.ML/Interfaces/ISlaPredictionService.cs",
        "SmartTickets.ML/Training/Quality/DatasetQualityService.cs",
        "SmartTickets.ML/Training/Evaluation/ModelEvaluationResult.cs",
        "SmartTickets.ML/Training/Evaluation/StatisticalEvaluation.cs",
        "SmartTickets.Infrastructure/ML/TrainingDataProvider.cs",
        "SmartTickets.Infrastructure/ML/SlaRiskTrainingDbContextFactory.cs",
        "SmartTickets.Infrastructure/ML/AgentMetricsProvider.cs",
        "SmartTickets.Infrastructure/ML/CollaboratorMetricsProvider.cs",
        "SmartTickets.Infrastructure/Data/AppDbContext.cs",
        "SmartTickets.Core/Entities/Ticket.cs",
        "SmartTickets.Core/Entities/Agent.cs",
        "SmartTickets.Core/Entities/Companies.cs",
        "SmartTickets.Core/Entities/Intervention.cs",
        "SmartTickets.Core/Entities/TicketCollaborateur.cs",
        "SmartTickets.Core/Enums/TicketStatus.cs",
        "SmartTickets.Core/Enums/TicketPriority.cs",
        "SmartTickets.ML/SmartTickets.ML.csproj",
        "SmartTickets.Infrastructure/SmartTickets.Infrastructure.csproj",
        "SmartTickets.Core/SmartTickets.Core.csproj",
        "SmartTickets.sln",
        "SmartTickets.Tests/SmartTickets.Tests.csproj",
        "SmartTickets.Tests/ML/ModelProviderFeatureSchemaVersionTests.cs",
        "SmartTickets.Tests/ML/ModelProviderFailClosedTests.cs",
        "SmartTickets.Tests/ML/MetadataGeneratorRoundTripTests.cs",
        "SmartTickets.Tests/ML/TrainerMetadataGenerationIntegrationTests.cs",
        "SmartTickets.Tests/ML/SlaRiskPipelineTests.cs",
        "SmartTickets.Tests/ML/SlaRiskFeaturesSyncTests.cs",
        "SmartTickets.Tests/ML/SlaLabelContractTests.cs",
        "SmartTickets.Tests/ML/AgentMetricsCalculatorPointInTimeTests.cs",
        "SmartTickets.Tests/ML/MetricsProviderPointInTimeTests.cs",
        "SmartTickets.Tests/ML/AsOfExtractionTests.cs",
        "SmartTickets.Tests/ML/TrainingDataProviderLoadTests.cs",
        "SmartTickets.Tests/ML/TrainerServiceSplitDeterminismTests.cs",
        "SmartTickets.Tests/ML/TrainerServiceTests.cs",
        "SmartTickets.Tests/ML/TrainerServiceFailClosedTests.cs",
        "SmartTickets.Tests/ML/TrainingRunLifecycleTests.cs",
        "SmartTickets.Tests/ML/TrainingLifecycleTests.cs",
        "SmartTickets.Tests/ML/TrainingInferenceParityTests.cs",
        "SmartTickets.Tests/ML/SlaRiskThresholdCalibrationTests.cs",
        "SmartTickets.Tests/ML/PitSourceDiscoveryTests.cs",
        "SmartTickets.Tests/ML/PipelineConcatenationSyncTests.cs",
        "SmartTickets.Tests/ML/PipelineDryRunTests.cs",
        "SmartTickets.Tests/ML/CanonicalArtifactPathTests.cs"
    ];

    public static IReadOnlyList<string> ReleaseRelevantSourcePaths { get; }
        = Array.AsReadOnly(SlaRiskReleaseRelevantSourcePaths);

    public static async Task<TrainingSourceSnapshotBinding> CreateTrainingSourceSnapshotAsync(
        string repositoryRoot,
        string? snapshotRelativePath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        EnsureValidCanonicalSourceSet();
        var root = Path.GetFullPath(repositoryRoot);
        var timestampUtc = DateTimeOffset.UtcNow;
        var relativePath = snapshotRelativePath
            ?? Path.Combine(
                "Diagnostics",
                "ML",
                "SlaRisk",
                "release",
                "source-snapshot",
                $"SlaRisk_PreTraining_Source_Snapshot_{timestampUtc.UtcDateTime:yyyyMMdd_HHmmssZ}.json");
        var snapshotPath = GetRepositoryFilePath(root, relativePath);
        if (File.Exists(snapshotPath))
        {
            throw new IOException($"Refusing to overwrite an existing training source snapshot: {relativePath}");
        }

        var gitHead = await RunGitAsync(root, "rev-parse HEAD").ConfigureAwait(false);
        var gitBranch = await RunGitAsync(root, "branch --show-current").ConfigureAwait(false);
        var gitStatus = await RunGitAsync(root, "status --porcelain --untracked-files=all").ConfigureAwait(false);
        var statusInventory = ParseGitStatus(gitStatus);
        var statusByPath = statusInventory
            .GroupBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Last().Status, StringComparer.OrdinalIgnoreCase);
        var files = new List<TrainingSourceSnapshotFile>(SlaRiskReleaseRelevantSourcePaths.Length);

        foreach (var sourcePath in SlaRiskReleaseRelevantSourcePaths)
        {
            var fullPath = GetRepositoryFilePath(root, sourcePath);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException(
                    $"Release-relevant training source is missing: {sourcePath}",
                    fullPath);
            }

            var sha256 = await ComputeFileSha256Async(fullPath).ConfigureAwait(false);
            files.Add(new TrainingSourceSnapshotFile
            {
                Path = sourcePath,
                Sha256 = sha256,
                GitStatus = statusByPath.GetValueOrDefault(sourcePath, "  ")
            });
        }

        var contractVersion = FeatureSchemaVersioning.GetVersion(typeof(SlaRiskData));
        var contractHash = FeatureSchemaVersioning.GetHash(typeof(SlaRiskData));
        var featureNames = SlaRiskPipeline.FinalFeatureNames;
        var fileSetSha256 = ComputeSourceFileSetSha256(files);
        var manifest = new
        {
            TrainingSourceFreezeStatus = "PRE_TRAINING_SOURCE_FREEZE_COMPLETE",
            SnapshotTimestampUtc = timestampUtc,
            GitHead = gitHead,
            GitBranch = gitBranch,
            WorktreeDirty = !string.IsNullOrWhiteSpace(gitStatus),
            CanonicalContract = new
            {
                FeatureSchemaVersion = contractVersion,
                ModelInputContractHash = contractHash,
                FeatureCount = featureNames.Length,
                FeatureNames = featureNames,
                FeatureNamesSha256 = ComputeSha256(Encoding.UTF8.GetBytes(string.Join("|", featureNames)))
            },
            SourceFilesSha256 = fileSetSha256,
            ReleaseRelevantFiles = files.Select(file => new
            {
                file.Path,
                file.Sha256,
                Status = file.GitStatus,
                ReleaseRelevant = true
            }),
            GitStatusInventory = statusInventory.Select(item => new
            {
                item.Path,
                item.Status
            })
        };
        var json = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
        Directory.CreateDirectory(Path.GetDirectoryName(snapshotPath)!);
        await using (var stream = new FileStream(
            snapshotPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            4096,
            FileOptions.Asynchronous))
        {
            var bytes = Encoding.UTF8.GetBytes(json);
            await stream.WriteAsync(bytes).ConfigureAwait(false);
        }

        var snapshotSha256 = await ComputeFileSha256Async(snapshotPath).ConfigureAwait(false);
        return new TrainingSourceSnapshotBinding
        {
            Path = Path.GetRelativePath(root, snapshotPath).Replace(Path.DirectorySeparatorChar, '/'),
            Sha256 = snapshotSha256,
            TimestampUtc = timestampUtc,
            GitHead = gitHead,
            GitBranch = gitBranch,
            WorktreeDirty = !string.IsNullOrWhiteSpace(gitStatus),
            Status = "PRE_TRAINING_SOURCE_FREEZE_COMPLETE",
            FileParityStatus = "SOURCE_FILE_PARITY_VERIFIED",
            ExpectedReleaseRelevantFileCount = files.Count,
            VerifiedReleaseRelevantFileCount = files.Count,
            SourceFilesSha256 = fileSetSha256,
            CurrentGitHead = gitHead,
            CurrentGitBranch = gitBranch,
            CurrentWorktreeDirty = !string.IsNullOrWhiteSpace(gitStatus)
        };
    }

    /// <summary>
    /// Verifies the pinned snapshot document and its internal source-set digest without reading source files.
    /// </summary>
    public static async Task<TrainingSourceSnapshotIntegrityResult> ValidateTrainingSourceSnapshotIntegrityAsync(
        string repositoryRoot,
        string snapshotRelativePath,
        string expectedSha256)
    {
        try
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
            ArgumentException.ThrowIfNullOrWhiteSpace(snapshotRelativePath);
            if (Path.IsPathRooted(snapshotRelativePath)
                || string.IsNullOrWhiteSpace(expectedSha256)
                || expectedSha256.Length != 64
                || !expectedSha256.All(Uri.IsHexDigit))
            {
                throw new InvalidDataException("Snapshot path or expected SHA-256 is invalid.");
            }

            var root = Path.GetFullPath(repositoryRoot);
            var snapshotPath = GetRepositoryFilePath(root, snapshotRelativePath);
            if (!File.Exists(snapshotPath))
            {
                throw new FileNotFoundException("The training source snapshot manifest is missing.", snapshotPath);
            }

            var actualSha256 = await ComputeFileSha256Async(snapshotPath).ConfigureAwait(false);
            if (!string.Equals(actualSha256, expectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    $"Snapshot SHA-256 mismatch. Expected={expectedSha256}; actual={actualSha256}.");
            }

            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(snapshotPath).ConfigureAwait(false));
            var manifest = document.RootElement;
            var snapshotStatus = manifest.GetProperty("TrainingSourceFreezeStatus").GetString();
            var timestampText = manifest.GetProperty("SnapshotTimestampUtc").GetString();
            var gitHead = manifest.GetProperty("GitHead").GetString();
            var gitBranch = manifest.GetProperty("GitBranch").GetString();
            var worktreeDirty = manifest.GetProperty("WorktreeDirty");
            var canonicalContract = manifest.GetProperty("CanonicalContract");

            if (!string.Equals(snapshotStatus, "PRE_TRAINING_SOURCE_FREEZE_COMPLETE", StringComparison.Ordinal)
                || !DateTimeOffset.TryParse(timestampText, CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out var timestampUtc)
                || string.IsNullOrWhiteSpace(gitHead)
                || string.IsNullOrWhiteSpace(gitBranch)
                || worktreeDirty.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                throw new InvalidDataException("Snapshot status or provenance fields are invalid.");
            }

            var featureNamesElement = canonicalContract.GetProperty("FeatureNames");
            var featureCount = canonicalContract.GetProperty("FeatureCount").GetInt32();
            var featureSchemaVersion = canonicalContract.GetProperty("FeatureSchemaVersion").GetInt32();
            var featureNamesHash = canonicalContract.GetProperty("FeatureNamesSha256").GetString();
            var modelInputContractHash = canonicalContract.GetProperty("ModelInputContractHash").GetString();
            if (featureNamesElement.ValueKind != JsonValueKind.Array
                || featureCount <= 0
                || featureSchemaVersion <= 0
                || featureNamesElement.EnumerateArray().Any(feature => feature.ValueKind != JsonValueKind.String)
                || featureNamesElement.GetArrayLength() != featureCount
                || !IsSha256(featureNamesHash)
                || !IsSha256(modelInputContractHash)
                || !string.Equals(
                    featureNamesHash,
                    ComputeSha256(Encoding.UTF8.GetBytes(string.Join(
                        "|", featureNamesElement.EnumerateArray().Select(feature => feature.GetString())))),
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Snapshot canonical contract is internally inconsistent.");
            }

            var releaseRelevantFiles = manifest.GetProperty("ReleaseRelevantFiles")
                .EnumerateArray()
                .Where(file => file.GetProperty("ReleaseRelevant").GetBoolean())
                .ToArray();
            if (releaseRelevantFiles.Length == 0)
            {
                throw new InvalidDataException("Snapshot does not contain release-relevant source entries.");
            }

            var releasePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var sourceFiles = new List<TrainingSourceSnapshotFile>(releaseRelevantFiles.Length);
            foreach (var file in releaseRelevantFiles)
            {
                var relativePath = file.GetProperty("Path").GetString();
                var fileSha256 = file.GetProperty("Sha256").GetString();
                if (string.IsNullOrWhiteSpace(relativePath)
                    || Path.IsPathRooted(relativePath)
                    || relativePath.Split('/', '\\').Any(segment => segment is "" or "." or "..")
                    || !IsSha256(fileSha256))
                {
                    throw new InvalidDataException("Snapshot release-relevant source entry is invalid.");
                }

                var normalizedPath = NormalizeRelativePath(relativePath);
                if (!releasePaths.Add(normalizedPath))
                {
                    throw new InvalidDataException($"Snapshot contains a duplicate source path: {normalizedPath}.");
                }

                sourceFiles.Add(new TrainingSourceSnapshotFile
                {
                    Path = normalizedPath,
                    Sha256 = fileSha256!,
                    GitStatus = "  "
                });
            }

            var sourceFilesSha256 = ComputeSourceFileSetSha256(sourceFiles);
            var recordedSourceFilesSha256 = manifest.GetProperty("SourceFilesSha256").GetString();
            if (!string.Equals(
                sourceFilesSha256,
                recordedSourceFilesSha256,
                StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Snapshot source-file manifest digest is invalid.");
            }

            return new TrainingSourceSnapshotIntegrityResult
            {
                Path = NormalizeRelativePath(snapshotRelativePath),
                Sha256 = actualSha256,
                TimestampUtc = timestampUtc.ToUniversalTime(),
                GitHead = gitHead!,
                GitBranch = gitBranch!,
                WorktreeDirty = worktreeDirty.GetBoolean(),
                IntegrityStatus = "SNAPSHOT_INTEGRITY_VERIFIED",
                SourceParityStatus = "NOT_CHECKED",
                ReleaseRelevantFileCount = sourceFiles.Count,
                SourceFilesSha256 = sourceFilesSha256
            };
        }
        catch (Exception exception) when (exception is not OperationCanceledException
            && !exception.Message.StartsWith(TrainingSourceSnapshotMismatchCode, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"{TrainingSourceSnapshotMismatchCode}: {exception.Message}", exception);
        }
    }

    public static async Task<TrainingSourceSnapshotBinding> ValidateTrainingSourceSnapshotAsync(
        string repositoryRoot,
        string snapshotRelativePath,
        string expectedSha256,
        int? expectedReleaseRelevantFileCount = null,
        IReadOnlyCollection<string>? expectedReleaseRelevantPaths = null)
    {
        try
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
            ArgumentException.ThrowIfNullOrWhiteSpace(snapshotRelativePath);
            if (expectedReleaseRelevantFileCount.HasValue)
            {
                ArgumentOutOfRangeException.ThrowIfNegativeOrZero(expectedReleaseRelevantFileCount.Value);
            }
            EnsureValidCanonicalSourceSet();

            if (Path.IsPathRooted(snapshotRelativePath)
                || string.IsNullOrWhiteSpace(expectedSha256)
                || expectedSha256.Length != 64
                || !expectedSha256.All(Uri.IsHexDigit))
            {
                throw new InvalidDataException("Snapshot path or expected SHA-256 is invalid.");
            }

            var root = Path.GetFullPath(repositoryRoot);
            var snapshotPath = GetRepositoryFilePath(root, snapshotRelativePath);

            if (!File.Exists(snapshotPath))
            {
                throw new FileNotFoundException("The training source snapshot manifest is missing.", snapshotPath);
            }

            var actualSha256 = await ComputeFileSha256Async(snapshotPath).ConfigureAwait(false);
            if (!string.Equals(actualSha256, expectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    $"Snapshot SHA-256 mismatch. Expected={expectedSha256}; actual={actualSha256}.");
            }

            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(snapshotPath).ConfigureAwait(false));
            var manifest = document.RootElement;
            var snapshotStatus = manifest.GetProperty("TrainingSourceFreezeStatus").GetString();
            var timestampText = manifest.GetProperty("SnapshotTimestampUtc").GetString();
            var gitHead = manifest.GetProperty("GitHead").GetString();
            var gitBranch = manifest.GetProperty("GitBranch").GetString();
            var worktreeDirty = manifest.GetProperty("WorktreeDirty");
            var canonicalContract = manifest.GetProperty("CanonicalContract");
            var expectedVersion = FeatureSchemaVersioning.GetVersion(typeof(SlaRiskData));
            var expectedContractHash = FeatureSchemaVersioning.GetHash(typeof(SlaRiskData));
            var expectedFeatureNames = SlaRiskPipeline.FinalFeatureNames;

            if (!string.Equals(snapshotStatus, "PRE_TRAINING_SOURCE_FREEZE_COMPLETE", StringComparison.Ordinal)
                || !DateTimeOffset.TryParse(timestampText, CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out var timestampUtc)
                || string.IsNullOrWhiteSpace(gitHead)
                || string.IsNullOrWhiteSpace(gitBranch)
                || worktreeDirty.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
                || canonicalContract.GetProperty("FeatureSchemaVersion").GetInt32() != expectedVersion
                || !string.Equals(canonicalContract.GetProperty("ModelInputContractHash").GetString(),
                    expectedContractHash, StringComparison.OrdinalIgnoreCase)
                || canonicalContract.GetProperty("FeatureCount").GetInt32() != expectedFeatureNames.Length
                || !string.Equals(
                    canonicalContract.GetProperty("FeatureNamesSha256").GetString(),
                    ComputeSha256(Encoding.UTF8.GetBytes(string.Join("|", expectedFeatureNames))),
                    StringComparison.OrdinalIgnoreCase)
                || canonicalContract.GetProperty("FeatureNames").ValueKind != JsonValueKind.Array
                || !canonicalContract.GetProperty("FeatureNames").EnumerateArray()
                    .Select(feature => feature.GetString())
                    .SequenceEqual(expectedFeatureNames, StringComparer.Ordinal))
            {
                throw new InvalidDataException("Snapshot status, provenance, or canonical SlaRisk contract is invalid.");
            }

            var releaseRelevantFiles = manifest.GetProperty("ReleaseRelevantFiles")
                .EnumerateArray()
                .Where(file => file.GetProperty("ReleaseRelevant").GetBoolean())
                .ToArray();
            IReadOnlyCollection<string>? expectedPaths = expectedReleaseRelevantPaths is null
                ? expectedReleaseRelevantFileCount.HasValue
                    ? null
                    : SlaRiskReleaseRelevantSourcePaths
                : expectedReleaseRelevantPaths.Select(NormalizeRelativePath).ToArray();
            var expectedFileCount = expectedReleaseRelevantFileCount
                ?? expectedPaths?.Count
                ?? SlaRiskReleaseRelevantSourcePaths.Length;
            if (releaseRelevantFiles.Length != expectedFileCount)
            {
                throw new InvalidOperationException(
                    $"{TrainingSourceFileParityMismatchCode}: expected {expectedFileCount} " +
                    $"release-relevant files but the pinned manifest contains {releaseRelevantFiles.Length}.");
            }

            var baselinePaths = manifest.GetProperty("GitStatusInventory")
                .EnumerateArray()
                .Select(item => item.GetProperty("Path").GetString())
                .OfType<string>()
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var releasePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var duplicatePaths = new List<string>();
            var unexpectedPaths = new List<string>();
            var missingPaths = new List<string>();
            var changedPaths = new List<string>();
            var verifiedFileCount = 0;
            var verifiedFiles = new List<TrainingSourceSnapshotFile>();

            foreach (var file in releaseRelevantFiles)
            {
                var relativePath = file.GetProperty("Path").GetString();
                var expectedFileSha256 = file.GetProperty("Sha256").GetString();
                if (string.IsNullOrWhiteSpace(relativePath)
                    || Path.IsPathRooted(relativePath)
                    || relativePath.Split('/', '\\').Any(segment => segment is "" or "." or "..")
                    || string.IsNullOrWhiteSpace(expectedFileSha256)
                    || expectedFileSha256.Length != 64
                    || !expectedFileSha256.All(Uri.IsHexDigit))
                {
                    unexpectedPaths.Add(relativePath ?? "<empty-path>");
                    continue;
                }

                var normalizedRelativePath = relativePath.Replace('\\', '/');
                if (!releasePaths.Add(normalizedRelativePath))
                {
                    duplicatePaths.Add(normalizedRelativePath);
                    continue;
                }

                string sourcePath;
                try
                {
                    sourcePath = GetRepositoryFilePath(root, normalizedRelativePath);
                }
                catch (InvalidDataException)
                {
                    unexpectedPaths.Add(normalizedRelativePath);
                    continue;
                }

                if (!File.Exists(sourcePath))
                {
                    missingPaths.Add(normalizedRelativePath);
                    continue;
                }

                string actualFileSha256;
                try
                {
                    actualFileSha256 = await ComputeFileSha256Async(sourcePath).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    missingPaths.Add(normalizedRelativePath);
                    continue;
                }

                if (!string.Equals(actualFileSha256, expectedFileSha256, StringComparison.OrdinalIgnoreCase))
                {
                    changedPaths.Add(normalizedRelativePath);
                    continue;
                }

                verifiedFileCount++;
                verifiedFiles.Add(new TrainingSourceSnapshotFile
                {
                    Path = normalizedRelativePath,
                    Sha256 = expectedFileSha256!,
                    GitStatus = "  "
                });
            }

            if (releasePaths.Count != releaseRelevantFiles.Length)
            {
                duplicatePaths.Add("ReleaseRelevantFiles contains duplicate paths.");
            }

            if (expectedPaths is not null)
            {
                var expectedPathSet = expectedPaths.ToHashSet(StringComparer.OrdinalIgnoreCase);
                unexpectedPaths.AddRange(releasePaths.Except(expectedPathSet, StringComparer.OrdinalIgnoreCase));
                missingPaths.AddRange(expectedPathSet.Except(releasePaths, StringComparer.OrdinalIgnoreCase));
            }

            var unexpectedCurrentSourceFiles = await FindUnexpectedReleaseSourceFilesAsync(
                root,
                baselinePaths,
                releasePaths).ConfigureAwait(false);
            unexpectedPaths.AddRange(unexpectedCurrentSourceFiles);

            if (duplicatePaths.Count > 0 || unexpectedPaths.Count > 0
                || missingPaths.Count > 0 || changedPaths.Count > 0
                || verifiedFileCount != expectedFileCount)
            {
                throw new InvalidOperationException(
                    $"{TrainingSourceFileParityMismatchCode}: " +
                    $"verified={verifiedFileCount}/{expectedFileCount}; " +
                    $"missing=[{string.Join(",", missingPaths)}]; " +
                    $"changed=[{string.Join(",", changedPaths)}]; " +
                    $"unexpected=[{string.Join(",", unexpectedPaths)}]; " +
                    $"duplicates=[{string.Join(",", duplicatePaths)}].");
            }

            var sourceFilesSha256 = ComputeSourceFileSetSha256(verifiedFiles);
            if (!string.Equals(
                manifest.GetProperty("SourceFilesSha256").GetString(),
                sourceFilesSha256,
                StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Snapshot source-file manifest digest is invalid.");
            }

            var currentGit = await CaptureCurrentGitProvenanceAsync(root).ConfigureAwait(false);
            return new TrainingSourceSnapshotBinding
            {
                Path = snapshotRelativePath.Replace(Path.DirectorySeparatorChar, '/'),
                Sha256 = actualSha256,
                TimestampUtc = timestampUtc.ToUniversalTime(),
                GitHead = gitHead!,
                GitBranch = gitBranch!,
                WorktreeDirty = worktreeDirty.GetBoolean(),
                Status = snapshotStatus!,
                FileParityStatus = "SOURCE_FILE_PARITY_VERIFIED",
                ExpectedReleaseRelevantFileCount = expectedFileCount,
                VerifiedReleaseRelevantFileCount = verifiedFileCount,
                SourceFilesSha256 = sourceFilesSha256,
                CurrentGitHead = currentGit.GitHead,
                CurrentGitBranch = currentGit.GitBranch,
                CurrentWorktreeDirty = currentGit.IsDirty
            };
        }
        catch (Exception exception) when (exception is not OperationCanceledException
            && !exception.Message.StartsWith(TrainingSourceSnapshotMismatchCode, StringComparison.Ordinal)
            && !exception.Message.StartsWith(TrainingSourceFileParityMismatchCode, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"{TrainingSourceSnapshotMismatchCode}: {exception.Message}", exception);
        }
    }

    private static async Task<IReadOnlyList<string>> FindUnexpectedReleaseSourceFilesAsync(
        string repositoryRoot,
        IReadOnlySet<string> baselinePaths,
        IReadOnlySet<string> releasePaths)
    {
        if (!Directory.Exists(Path.Combine(repositoryRoot, ".git"))
            && !File.Exists(Path.Combine(repositoryRoot, ".git")))
        {
            return Array.Empty<string>();
        }

        var currentStatus = await RunGitAsync(
            repositoryRoot,
            "status --porcelain --untracked-files=all").ConfigureAwait(false);
        var sourceRoots = new[]
        {
            "SmartTickets.ML/",
            "SmartTickets.Infrastructure/ML/",
            "SmartTickets.Core/Entities/",
            "SmartTickets.Tests/ML/"
        };

        return currentStatus
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Length > 3 ? line[3..].Replace('\\', '/') : string.Empty)
            .Where(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".props", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".targets", StringComparison.OrdinalIgnoreCase))
            .Where(path => sourceRoots.Any(root => path.StartsWith(root, StringComparison.OrdinalIgnoreCase)))
            .Where(path => !baselinePaths.Contains(path) && !releasePaths.Contains(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static async Task<(string GitHead, string GitBranch, bool IsDirty, string SourceFilesSha256)>
        CaptureTrainingSourceProvenanceAsync(string repositoryRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        var hasGitMetadata = Directory.Exists(Path.Combine(repositoryRoot, ".git"))
            || File.Exists(Path.Combine(repositoryRoot, ".git"));
        var gitHead = hasGitMetadata
            ? await RunGitAsync(repositoryRoot, "rev-parse HEAD").ConfigureAwait(false)
            : "UNKNOWN";
        var gitBranch = hasGitMetadata
            ? await RunGitAsync(repositoryRoot, "branch --show-current").ConfigureAwait(false)
            : "UNKNOWN";
        var gitStatus = hasGitMetadata
            ? await RunGitAsync(repositoryRoot, "status --porcelain --untracked-files=all").ConfigureAwait(false)
            : "SOURCE_ARCHIVE";
        var files = new List<TrainingSourceSnapshotFile>(SlaRiskReleaseRelevantSourcePaths.Length);
        foreach (var relativePath in SlaRiskReleaseRelevantSourcePaths)
        {
            var path = GetRepositoryFilePath(repositoryRoot, relativePath);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"Training source snapshot file is missing: {relativePath}", path);
            }

            files.Add(new TrainingSourceSnapshotFile
            {
                Path = relativePath,
                Sha256 = await ComputeFileSha256Async(path).ConfigureAwait(false),
                GitStatus = "  "
            });
        }

        return (
            gitHead,
            gitBranch,
            !hasGitMetadata || !string.IsNullOrWhiteSpace(gitStatus),
            ComputeSourceFileSetSha256(files));
    }

    private static async Task<(string GitHead, string GitBranch, bool IsDirty)> CaptureCurrentGitProvenanceAsync(
        string repositoryRoot)
    {
        if (!Directory.Exists(Path.Combine(repositoryRoot, ".git"))
            && !File.Exists(Path.Combine(repositoryRoot, ".git")))
        {
            return ("UNKNOWN", "UNKNOWN", true);
        }

        var gitHead = await RunGitAsync(repositoryRoot, "rev-parse HEAD").ConfigureAwait(false);
        var gitBranch = await RunGitAsync(repositoryRoot, "branch --show-current").ConfigureAwait(false);
        var gitStatus = await RunGitAsync(repositoryRoot, "status --porcelain --untracked-files=all")
            .ConfigureAwait(false);
        return (gitHead, gitBranch, !string.IsNullOrWhiteSpace(gitStatus));
    }

    private static IReadOnlyList<GitStatusEntry> ParseGitStatus(string gitStatus)
        => gitStatus.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(line => line.Length >= 3)
            .Select(line =>
            {
                var status = line[..2];
                var path = line[3..];
                var renameSeparator = path.LastIndexOf(" -> ", StringComparison.Ordinal);
                if (renameSeparator >= 0)
                {
                    path = path[(renameSeparator + 4)..];
                }

                return new GitStatusEntry(NormalizeRelativePath(path), status);
            })
            .ToArray();

    private static string NormalizeRelativePath(string path)
        => path.Replace('\\', '/');

    private static string GetRepositoryFilePath(string repositoryRoot, string relativePath)
    {
        if (Path.IsPathRooted(relativePath)
            || relativePath.Split('/', '\\').Any(segment => segment is "" or "." or ".."))
        {
            throw new InvalidDataException("Training source path must be a normalized repository-relative path.");
        }

        var root = Path.GetFullPath(repositoryRoot);
        var fullPath = Path.GetFullPath(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        var rootPrefix = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(rootPrefix, OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal))
        {
            throw new InvalidDataException("Training source path must remain inside the repository root.");
        }

        return fullPath;
    }

    private static string ComputeSourceFileSetSha256(IEnumerable<TrainingSourceSnapshotFile> files)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var file in files.OrderBy(item => item.Path, StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes($"{file.Path}:{file.Sha256}\n"));
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static void EnsureValidCanonicalSourceSet()
    {
        var paths = SlaRiskReleaseRelevantSourcePaths;
        if (paths.Length == 0
            || paths.Distinct(StringComparer.OrdinalIgnoreCase).Count() != paths.Length
            || paths.Any(path => string.IsNullOrWhiteSpace(path)
                || Path.IsPathRooted(path)
                || path.Split('/', '\\').Any(segment => segment is "" or "." or "..")))
        {
            throw new InvalidOperationException(
                $"{TrainingSourceFileParityMismatchCode}: canonical SlaRisk release source set is invalid.");
        }
    }

    private static string ComputeSha256(byte[] bytes)
        => Convert.ToHexString(SHA256.HashData(bytes));

    private static bool IsSha256(string? value)
        => value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private sealed record GitStatusEntry(string Path, string Status);

    private sealed record TrainingSourceSnapshotFile
    {
        public required string Path { get; init; }
        public required string Sha256 { get; init; }
        public required string GitStatus { get; init; }
    }

    private static async Task<string> RunGitAsync(string repositoryRoot, string arguments)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "git",
                Arguments = arguments,
                WorkingDirectory = repositoryRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };
        process.StartInfo.Environment.Remove("GIT_CONFIG_COUNT");
        if (!process.Start())
        {
            throw new InvalidOperationException($"Could not start git {arguments} for training source provenance.");
        }

        var stdout = await process.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
        var stderr = await process.StandardError.ReadToEndAsync().ConfigureAwait(false);
        await process.WaitForExitAsync().ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"git {arguments} failed while capturing training source provenance: {stderr.Trim()}");
        }

        return stdout.Trim();
    }

    public static string ComputeCanonicalMetadataHashFromJson(string metadataJson)
    {
        using var doc = JsonDocument.Parse(metadataJson);
        var canonical = CanonicalizeWithoutMetadataHash(doc.RootElement);
        using var sha = SHA256.Create();
        var bytes = System.Text.Encoding.UTF8.GetBytes(canonical);
        return Convert.ToHexString(sha.ComputeHash(bytes));
    }

    private static string CanonicalizeWithoutMetadataHash(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var entries = new List<string>();
            foreach (var property in element.EnumerateObject())
            {
                if (property.NameEquals("MetadataSHA256"))
                    continue;

                entries.Add(JsonSerializer.Serialize(property.Name) + ":" + CanonicalizeWithoutMetadataHash(property.Value));
            }

            entries.Sort(StringComparer.Ordinal);
            return "{" + string.Join(",", entries) + "}";
        }

        if (element.ValueKind == JsonValueKind.Array)
        {
            var items = element.EnumerateArray().Select(CanonicalizeWithoutMetadataHash).ToArray();
            return "[" + string.Join(",", items) + "]";
        }

        if (element.ValueKind == JsonValueKind.String)
        {
            return JsonSerializer.Serialize(element.GetString());
        }

        if (element.ValueKind == JsonValueKind.Number || element.ValueKind == JsonValueKind.True || element.ValueKind == JsonValueKind.False || element.ValueKind == JsonValueKind.Null)
        {
            return element.GetRawText();
        }

        return "null";
    }

    private static async Task<string> ComputeFileSha256Async(string path)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous);
        var hash = await SHA256.HashDataAsync(stream).ConfigureAwait(false);
        return Convert.ToHexString(hash);
    }

    /// <summary>
    /// Generate metadata file: compute canonical hash excluding MetadataSHA256, set MetadataSHA256,
    /// write file, reload and recompute canonical hash and verify recorded==recomputed.
    /// Throws InvalidOperationException if verification fails.
    /// Returns a tuple: (RawMetadataFileSha256, CanonicalMetadataSha256, RecordedMetadataSha256).
    /// </summary>
    public static async Task<(string RawMetadataFileSha256, string CanonicalMetadataSha256, string RecordedMetadataSha256)> GenerateAndPersistMetadataAsync(object metadataObject, string path)
    {
        try
        {
            metadataObject = ApplyCanonicalModelInputContract(metadataObject);

            // Serialize without MetadataSHA256 by ensuring property is null/absent in the serialized form.
            // We rely on the canonicalizer to skip any MetadataSHA256 property if present.
            var options = new JsonSerializerOptions { WriteIndented = true };
            var provisionalJson = JsonSerializer.Serialize(metadataObject, options);

            // Compute canonical from provisional JSON (which may not contain MetadataSHA256 or may contain null)
            var canonical = ComputeCanonicalMetadataHashFromJson(provisionalJson!);

            // Now produce a final metadata object that includes the recorded canonical hash.
            // We'll parse into a JsonDocument, inject MetadataSHA256 property, and write out deterministically via JsonSerializer.
            using var doc = JsonDocument.Parse(provisionalJson!);
            var root = doc.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidOperationException("Metadata root must be a JSON object.");
            }

            // Preserve every original JSON token so canonical numeric values cannot
            // change between provisional hashing and the persisted round-trip.
            await using var output = new MemoryStream();
            await using (var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true }))
            {
                writer.WriteStartObject();
                foreach (var prop in root.EnumerateObject())
                {
                    writer.WritePropertyName(prop.Name);
                    if (prop.NameEquals("MetadataSHA256"))
                    {
                        writer.WriteStringValue(canonical);
                    }
                    else
                    {
                        writer.WriteRawValue(prop.Value.GetRawText(), skipInputValidation: true);
                    }
                }

                if (!root.TryGetProperty("MetadataSHA256", out _))
                {
                    writer.WriteString("MetadataSHA256", canonical);
                }

                writer.WriteEndObject();
                await writer.FlushAsync().ConfigureAwait(false);
            }

            await File.WriteAllTextAsync(path, Encoding.UTF8.GetString(output.ToArray())).ConfigureAwait(false);

            // Compute raw metadata file SHA256
            var rawSha = await ComputeFileSha256Async(path).ConfigureAwait(false);

            // Re-read and recompute canonical
            var reloadedJson = await File.ReadAllTextAsync(path).ConfigureAwait(false);
            var recomputedCanonical = ComputeCanonicalMetadataHashFromJson(reloadedJson!);

            // Extract recorded MetadataSHA256 from reloaded JSON
            using var reDoc = JsonDocument.Parse(reloadedJson!);
            string recorded = string.Empty;
            if (reDoc.RootElement.ValueKind == JsonValueKind.Object && reDoc.RootElement.TryGetProperty("MetadataSHA256", out var mprop) && mprop.ValueKind == JsonValueKind.String)
            {
                recorded = mprop.GetString() ?? string.Empty;
            }

            if (!string.Equals(recorded, recomputedCanonical, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Metadata canonical hash mismatch after write. Recorded={recorded} Recomputed={recomputedCanonical}");
            }

            return (rawSha, recomputedCanonical, recorded);
        }
        catch (Exception)
        {
            throw;
        }
    }

    private static object ApplyCanonicalModelInputContract(object metadataObject)
    {
        ArgumentNullException.ThrowIfNull(metadataObject);
        if (metadataObject is not ModelMetadata metadata)
        {
            return metadataObject;
        }

        var canonicalFeatureNames = metadata.Name.ToUpperInvariant() switch
        {
            "SLARISK" => SlaRiskPipeline.FinalFeatureNames,
            "SATISFACTION" => SatisfactionPipeline.FinalFeatureNames,
            _ => null
        };
        var inputType = metadata.Name.ToUpperInvariant() switch
        {
            "SLARISK" => typeof(SlaRiskData),
            "SATISFACTION" => typeof(SatisfactionData),
            _ => null
        };
        if (canonicalFeatureNames is null || inputType is null)
        {
            return metadataObject;
        }

        if (metadata.FeatureNames.Count > 0
            && !metadata.FeatureNames.SequenceEqual(canonicalFeatureNames, StringComparer.Ordinal))
        {
            throw new InvalidOperationException(
                $"{metadata.Name} metadata feature names do not match its canonical pipeline feature list.");
        }

        return metadata with
        {
            FeatureSchemaVersion = FeatureSchemaVersioning.GetVersion(inputType),
            ModelInputContractHash = FeatureSchemaVersioning.GetHash(inputType),
            FeatureNames = canonicalFeatureNames,
            FeatureCount = canonicalFeatureNames.Length
        };
    }
}
