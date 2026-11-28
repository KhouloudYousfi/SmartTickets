using System.Text.Json;
using System.Security.Cryptography;
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Provenance;
using SmartTickets.ML.Data.Models;
using SmartTickets.ML.Training.Quality;
using SmartTickets.ML.Training.Pipelines;
using SmartTickets.ML.Utilities;

namespace SmartTickets.Tests.ML;

public class MetadataGeneratorRoundTripTests
{
    private static string FindRepositoryRoot()
    {
        var configuredRoot = Environment.GetEnvironmentVariable("SMARTTICKETS_REPO_ROOT");
        if (!string.IsNullOrWhiteSpace(configuredRoot)
            && File.Exists(Path.Combine(configuredRoot, "SmartTickets.sln")))
        {
            return Path.GetFullPath(configuredRoot);
        }

        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var directory = new DirectoryInfo(start);
            while (directory is not null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "SmartTickets.sln")))
                {
                    return directory.FullName;
                }
                directory = directory.Parent;
            }
        }

        throw new DirectoryNotFoundException("SmartTickets repository root was not found.");
    }

    [Fact]
    public async Task MetadataGenerator_RoundTrip_WritesAndVerifiesHashes()
    {
        // Arrange: synthetic metadata object using ModelMetadata shape
        var meta = new ModelMetadata
        {
            Name = "unit-test-model",
            Algorithm = "UnitTestAlgo",
            TrainingSamples = 10,
            ValidationSamples = 2,
            FinalTestSamples = 2,
            TrainingConfiguration = new System.Collections.Generic.Dictionary<string, object> { ["param"] = 1 },
            MlContextRandomSeed = 42,
            FileHashSha256 = "DEADBEEF",
            FeatureSchemaVersion = 1,
            FeatureNames = ["FeatureA", "FeatureB"]
        };

        var tempFile = Path.Combine(Path.GetTempPath(), $"unit_test_model_{Guid.NewGuid():N}.metadata.json");
        try
        {
            // Act
            var (rawSha, canonical, recorded) = await MetadataGenerator.GenerateAndPersistMetadataAsync(meta, tempFile);

            // Assert
            Assert.False(string.IsNullOrWhiteSpace(rawSha));
            Assert.False(string.IsNullOrWhiteSpace(canonical));
            Assert.False(string.IsNullOrWhiteSpace(recorded));
            Assert.Equal(recorded, canonical, ignoreCase: true);

            // Also ensure the file contains MetadataSHA256 and the raw file sha differs (sanity)
            var fileJson = await File.ReadAllTextAsync(tempFile);
            Assert.Contains("MetadataSHA256", fileJson);
            Assert.Contains("FeatureNames", fileJson);
            Assert.Contains("FeatureA", fileJson);
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }

    [Fact]
    public async Task MetadataGenerator_RoundTrip_PreservesTrainingMetadata()
    {
        var meta = new ModelMetadata
        {
            Name = "snapshot-bound-model",
            Algorithm = "UnitTestAlgo",
            TrainingSamples = 5,
            ValidationSamples = 1,
            FinalTestSamples = 1,
            TrainingConfiguration = new System.Collections.Generic.Dictionary<string, object> { ["param"] = 1 },
            MlContextRandomSeed = 42,
            FileHashSha256 = "DEADBEEF",
            FeatureSchemaVersion = 1,
            FeatureNames = ["FeatureA", "FeatureB"]
        };

        var tempFile = Path.Combine(Path.GetTempPath(), $"snapshot_model_{Guid.NewGuid():N}.metadata.json");
        try
        {
            var (_, canonical, recorded) = await MetadataGenerator.GenerateAndPersistMetadataAsync(meta, tempFile);
            var fileJson = await File.ReadAllTextAsync(tempFile);
            Assert.Contains("\"Name\": \"snapshot-bound-model\"", fileJson);
            Assert.Equal(recorded, canonical, ignoreCase: true);
        }

        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }

    [Fact]
    public async Task MetadataGenerator_UsesCanonicalSlaRiskContractInsteadOfSuppliedPreviousVersion()
    {
        var expectedVersion = FeatureSchemaVersioning.GetVersion(typeof(SlaRiskData));
        var expectedHash = FeatureSchemaVersioning.GetHash(typeof(SlaRiskData));
        var meta = new ModelMetadata
        {
            Name = "SlaRisk",
            Algorithm = "UnitTestAlgo",
            TrainingSamples = 10,
            TrainingConfiguration = new System.Collections.Generic.Dictionary<string, object>(),
            FileHashSha256 = "DEADBEEF",
            FeatureSchemaVersion = 101485434,
            ModelInputContractHash = "previous-contract",
            FeatureNames = SlaRiskPipeline.FinalFeatureNames,
            FeatureCount = 30
        };
        var tempFile = Path.Combine(Path.GetTempPath(), $"slarisk_contract_{Guid.NewGuid():N}.metadata.json");

        try
        {
            await MetadataGenerator.GenerateAndPersistMetadataAsync(meta, tempFile);
            var generated = JsonSerializer.Deserialize<ModelMetadata>(await File.ReadAllTextAsync(tempFile))!;

            Assert.Equal(expectedVersion, generated.FeatureSchemaVersion);
            Assert.Equal(expectedHash, generated.ModelInputContractHash);
            Assert.Equal(SlaRiskPipeline.FinalFeatureNames, generated.FeatureNames);
            Assert.Equal(23, generated.FeatureCount);
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }

    [CanonicalModelArtifactFact]
    public async Task MetadataGenerator_CapturesTrainingSourceGitAndSnapshotProvenance()
    {
        var repositoryRoot = FindRepositoryRoot();

        var provenance = await MetadataGenerator.CaptureTrainingSourceProvenanceAsync(repositoryRoot);

        Assert.False(string.IsNullOrWhiteSpace(provenance.GitHead));
        Assert.Equal(64, provenance.SourceFilesSha256.Length);
        Assert.All(provenance.SourceFilesSha256, character => Assert.Contains(character, "0123456789ABCDEF"));
    }

    [Fact]
    public async Task MetadataGenerator_ValidatesPinnedPreTrainingSnapshotAndReturnsItsProvenance()
    {
        var root = Path.Combine(Path.GetTempPath(), $"slarisk_snapshot_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);

        try
        {
            var fixture = await CreateSnapshotFixtureAsync(root);
            var binding = await MetadataGenerator.ValidateTrainingSourceSnapshotAsync(
                root, fixture.RelativePath, fixture.ManifestSha256, expectedReleaseRelevantFileCount: 1);

            Assert.Equal(fixture.RelativePath, binding.Path);
            Assert.Equal(fixture.ManifestSha256, binding.Sha256);
            Assert.Equal(DateTimeOffset.Parse("2026-09-27T21:29:32.1277765Z"), binding.TimestampUtc);
            Assert.Equal("8010916aa9dfafb593593e7b5e193a298972a565", binding.GitHead);
            Assert.Equal("fix/ml-seed-auth-and-ml", binding.GitBranch);
            Assert.True(binding.WorktreeDirty);
            Assert.Equal("PRE_TRAINING_SOURCE_FREEZE_COMPLETE", binding.Status);
            Assert.Equal("SOURCE_FILE_PARITY_VERIFIED", binding.FileParityStatus);
            Assert.Equal(1, binding.ExpectedReleaseRelevantFileCount);
            Assert.Equal(1, binding.VerifiedReleaseRelevantFileCount);
        }
        finally
        {
            DeleteTemporaryDirectory(root);
        }
    }

    [Fact]
    public async Task MetadataGenerator_RejectsSnapshotWithIncorrectDocumentHashForIntegrityValidation()
    {
        var root = Path.Combine(Path.GetTempPath(), $"slarisk_snapshot_integrity_hash_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);

        try
        {
            var fixture = await CreateSnapshotFixtureAsync(root);
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                MetadataGenerator.ValidateTrainingSourceSnapshotIntegrityAsync(
                    root, fixture.RelativePath, new string('A', 64)));

            Assert.Contains(MetadataGenerator.TrainingSourceSnapshotMismatchCode, exception.Message);
            Assert.Contains("Snapshot SHA-256 mismatch", exception.Message);
        }
        finally
        {
            DeleteTemporaryDirectory(root);
        }
    }

    [Fact]
    public async Task MetadataGenerator_RejectsSnapshotWithIncorrectInternalSourceDigest()
    {
        var root = Path.Combine(Path.GetTempPath(), $"slarisk_snapshot_integrity_digest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);

        try
        {
            var fixture = await CreateSnapshotFixtureAsync(root);
            var manifest = JsonNode.Parse(await File.ReadAllTextAsync(fixture.ManifestPath))!.AsObject();
            manifest["SourceFilesSha256"] = new string('A', 64);
            await File.WriteAllTextAsync(fixture.ManifestPath, manifest.ToJsonString());
            var manifestSha = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(fixture.ManifestPath)));

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                MetadataGenerator.ValidateTrainingSourceSnapshotIntegrityAsync(
                    root, fixture.RelativePath, manifestSha));

            Assert.Contains(MetadataGenerator.TrainingSourceSnapshotMismatchCode, exception.Message);
            Assert.Contains("source-file manifest digest is invalid", exception.Message);
        }
        finally
        {
            DeleteTemporaryDirectory(root);
        }
    }

    [Fact]
    public async Task MetadataGenerator_ReportsIntegrityWithoutParityWhenHistoricalSourceIsMissing()
    {
        var root = Path.Combine(Path.GetTempPath(), $"slarisk_snapshot_integrity_missing_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);

        try
        {
            var fixture = await CreateSnapshotFixtureAsync(root);
            File.Delete(fixture.SourcePath);

            var integrity = await MetadataGenerator.ValidateTrainingSourceSnapshotIntegrityAsync(
                root, fixture.RelativePath, fixture.ManifestSha256);

            Assert.Equal("SNAPSHOT_INTEGRITY_VERIFIED", integrity.IntegrityStatus);
            Assert.Equal("NOT_CHECKED", integrity.SourceParityStatus);
            Assert.Equal(1, integrity.ReleaseRelevantFileCount);

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                MetadataGenerator.ValidateTrainingSourceSnapshotAsync(
                    root, fixture.RelativePath, fixture.ManifestSha256, expectedReleaseRelevantFileCount: 1));
            Assert.Contains("missing=[src/TrainingSource.cs]", exception.Message);
        }
        finally
        {
            DeleteTemporaryDirectory(root);
        }
    }

    [Fact]
    public async Task MetadataGenerator_ReportsIntegrityWithoutParityWhenHistoricalSourceChanged()
    {
        var root = Path.Combine(Path.GetTempPath(), $"slarisk_snapshot_integrity_changed_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);

        try
        {
            var fixture = await CreateSnapshotFixtureAsync(root);
            await File.WriteAllTextAsync(fixture.SourcePath, "changed source");

            var integrity = await MetadataGenerator.ValidateTrainingSourceSnapshotIntegrityAsync(
                root, fixture.RelativePath, fixture.ManifestSha256);

            Assert.Equal("SNAPSHOT_INTEGRITY_VERIFIED", integrity.IntegrityStatus);
            Assert.Equal("NOT_CHECKED", integrity.SourceParityStatus);

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                MetadataGenerator.ValidateTrainingSourceSnapshotAsync(
                    root, fixture.RelativePath, fixture.ManifestSha256, expectedReleaseRelevantFileCount: 1));
            Assert.Contains("changed=[src/TrainingSource.cs]", exception.Message);
        }
        finally
        {
            DeleteTemporaryDirectory(root);
        }
    }

    [Fact]
    public async Task MetadataGenerator_IntegrityResultNeverClaimsSourceParityWasChecked()
    {
        var root = Path.Combine(Path.GetTempPath(), $"slarisk_snapshot_integrity_status_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);

        try
        {
            var fixture = await CreateSnapshotFixtureAsync(root);
            var result = await MetadataGenerator.ValidateTrainingSourceSnapshotIntegrityAsync(
                root, fixture.RelativePath, fixture.ManifestSha256);

            Assert.Equal("SNAPSHOT_INTEGRITY_VERIFIED", result.IntegrityStatus);
            Assert.Equal("NOT_CHECKED", result.SourceParityStatus);
        }
        finally
        {
            DeleteTemporaryDirectory(root);
        }
    }

    [Fact]
    public async Task MetadataGenerator_RejectsLegacySnapshotWithoutFinalProvenanceFields()
    {
        var repositoryRoot = FindRepositoryRoot();
        const string relativePath = "Diagnostics/ML/SlaRisk/release/source-snapshot/SlaRisk_PreTraining_Source_Snapshot_20260927_212932Z.json";
        const string expectedSha256 = "5F37ACDFC7F7849E0D3DADDB7D25BF9959FE5C2133EBCDBDA8A5E064E8B1EBE0";

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            MetadataGenerator.ValidateTrainingSourceSnapshotAsync(repositoryRoot, relativePath, expectedSha256));

        Assert.Contains(MetadataGenerator.TrainingSourceSnapshotMismatchCode, exception.Message);
    }

    [Fact]
    public async Task MetadataGenerator_RejectsMissingOrChangedPinnedSnapshot()
    {
        var root = Path.Combine(Path.GetTempPath(), $"slarisk_snapshot_invalid_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var snapshotPath = Path.Combine(root, "snapshot.json");
        await File.WriteAllTextAsync(snapshotPath, "{}");

        try
        {
            var missing = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                MetadataGenerator.ValidateTrainingSourceSnapshotAsync(
                    root, "missing.json", new string('A', 64)));
            Assert.Contains(MetadataGenerator.TrainingSourceSnapshotMismatchCode, missing.Message);

            var mismatch = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                MetadataGenerator.ValidateTrainingSourceSnapshotAsync(
                    root, "snapshot.json", new string('A', 64)));
            Assert.Contains(MetadataGenerator.TrainingSourceSnapshotMismatchCode, mismatch.Message);
        }
        finally
        {
            DeleteTemporaryDirectory(root);
        }
    }

    [Fact]
    public async Task MetadataGenerator_RejectsOneChangedReleaseRelevantSourceFile()
    {
        var root = Path.Combine(Path.GetTempPath(), $"slarisk_snapshot_changed_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var fixture = await CreateSnapshotFixtureAsync(root);
            await File.WriteAllTextAsync(fixture.SourcePath, "changed source");

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                MetadataGenerator.ValidateTrainingSourceSnapshotAsync(
                    root, fixture.RelativePath, fixture.ManifestSha256, expectedReleaseRelevantFileCount: 1));

            Assert.Contains(MetadataGenerator.TrainingSourceFileParityMismatchCode, exception.Message);
            Assert.Contains("src/TrainingSource.cs", exception.Message);
            Assert.Contains("changed=[src/TrainingSource.cs]", exception.Message);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task MetadataGenerator_RejectsMissingReleaseRelevantSourceFile()
    {
        var root = Path.Combine(Path.GetTempPath(), $"slarisk_snapshot_missing_source_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var fixture = await CreateSnapshotFixtureAsync(root);
            File.Delete(fixture.SourcePath);

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                MetadataGenerator.ValidateTrainingSourceSnapshotAsync(
                    root, fixture.RelativePath, fixture.ManifestSha256, expectedReleaseRelevantFileCount: 1));

            Assert.Contains(MetadataGenerator.TrainingSourceFileParityMismatchCode, exception.Message);
            Assert.Contains("missing=[src/TrainingSource.cs]", exception.Message);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task MetadataGenerator_RejectsUnexpectedReleaseRelevantManifestEntry()
    {
        var root = Path.Combine(Path.GetTempPath(), $"slarisk_snapshot_extra_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var fixture = await CreateSnapshotFixtureAsync(root, includeSecondFile: true);

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                MetadataGenerator.ValidateTrainingSourceSnapshotAsync(
                    root,
                    fixture.RelativePath,
                    fixture.ManifestSha256,
                    expectedReleaseRelevantPaths: ["src/TrainingSource.cs", "src/ExpectedSource.cs"]));

            Assert.Contains(MetadataGenerator.TrainingSourceFileParityMismatchCode, exception.Message);
            Assert.Contains("unexpected=[src/UnexpectedSource.cs]", exception.Message);
            Assert.Contains("missing=[src/ExpectedSource.cs]", exception.Message);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task MetadataGenerator_RejectsSnapshotWithIncompleteSourceManifest()
    {
        var root = Path.Combine(Path.GetTempPath(), $"slarisk_snapshot_incomplete_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var fixture = await CreateSnapshotFixtureAsync(root);
            var manifest = JsonNode.Parse(await File.ReadAllTextAsync(fixture.ManifestPath))!.AsObject();
            manifest.Remove("SourceFilesSha256");
            await File.WriteAllTextAsync(fixture.ManifestPath, manifest.ToJsonString());
            var manifestSha = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(fixture.ManifestPath)));

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                MetadataGenerator.ValidateTrainingSourceSnapshotAsync(
                    root,
                    fixture.RelativePath,
                    manifestSha,
                    expectedReleaseRelevantPaths: ["src/TrainingSource.cs"]));

            Assert.Contains(MetadataGenerator.TrainingSourceSnapshotMismatchCode, exception.Message);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task MetadataGenerator_RejectsUnexpectedCurrentReleaseSourceNotPinnedByTheSnapshot()
    {
        var root = Path.Combine(Path.GetTempPath(), $"slarisk_snapshot_unexpected_source_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var fixture = await CreateSnapshotFixtureAsync(root);
            var unexpectedPath = Path.Combine(root, "SmartTickets.ML", "Training", "UnexpectedSource.cs");
            Directory.CreateDirectory(Path.GetDirectoryName(unexpectedPath)!);
            await File.WriteAllTextAsync(unexpectedPath, "untracked effective source");
            await RunGitAsync(root, "init");

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                MetadataGenerator.ValidateTrainingSourceSnapshotAsync(
                    root, fixture.RelativePath, fixture.ManifestSha256, expectedReleaseRelevantFileCount: 1));

            Assert.Contains(MetadataGenerator.TrainingSourceFileParityMismatchCode, exception.Message);
            Assert.Contains("SmartTickets.ML/Training/UnexpectedSource.cs", exception.Message);
            Assert.Contains("unexpected=[SmartTickets.ML/Training/UnexpectedSource.cs]", exception.Message);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task MetadataGenerator_RejectsSnapshotWithMismatchedFeatureSchemaVersion()
    {
        var root = Path.Combine(Path.GetTempPath(), $"slarisk_snapshot_schema_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var fixture = await CreateSnapshotFixtureAsync(
                root, featureSchemaVersion: FeatureSchemaVersioning.GetVersion(typeof(SlaRiskData)) + 1);

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                MetadataGenerator.ValidateTrainingSourceSnapshotAsync(
                    root, fixture.RelativePath, fixture.ManifestSha256, expectedReleaseRelevantFileCount: 1));

            Assert.Contains(MetadataGenerator.TrainingSourceSnapshotMismatchCode, exception.Message);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task MetadataGenerator_RejectsSnapshotWithMismatchedModelInputContractHash()
    {
        var root = Path.Combine(Path.GetTempPath(), $"slarisk_snapshot_contract_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var fixture = await CreateSnapshotFixtureAsync(root, modelInputContractHash: new string('A', 64));

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                MetadataGenerator.ValidateTrainingSourceSnapshotAsync(
                    root, fixture.RelativePath, fixture.ManifestSha256, expectedReleaseRelevantFileCount: 1));

            Assert.Contains(MetadataGenerator.TrainingSourceSnapshotMismatchCode, exception.Message);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task MetadataGenerator_RejectsSnapshotWithMismatchedFeatureCount()
    {
        var root = Path.Combine(Path.GetTempPath(), $"slarisk_snapshot_feature_count_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var fixture = await CreateSnapshotFixtureAsync(
                root, featureCount: SlaRiskPipeline.FinalFeatureNames.Length + 1);

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                MetadataGenerator.ValidateTrainingSourceSnapshotAsync(
                    root, fixture.RelativePath, fixture.ManifestSha256, expectedReleaseRelevantFileCount: 1));

            Assert.Contains(MetadataGenerator.TrainingSourceSnapshotMismatchCode, exception.Message);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task MetadataGenerator_RejectsSnapshotWhenManifestChangesAfterItsHashWasPinned()
    {
        var root = Path.Combine(Path.GetTempPath(), $"slarisk_snapshot_manifest_changed_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var fixture = await CreateSnapshotFixtureAsync(root);
            await File.AppendAllTextAsync(fixture.ManifestPath, " ");

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                MetadataGenerator.ValidateTrainingSourceSnapshotAsync(
                    root, fixture.RelativePath, fixture.ManifestSha256, expectedReleaseRelevantFileCount: 1));

            Assert.Contains(MetadataGenerator.TrainingSourceSnapshotMismatchCode, exception.Message);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task MetadataGenerator_RejectsIncorrectPinnedSnapshotHash()
    {
        var root = Path.Combine(Path.GetTempPath(), $"slarisk_snapshot_wrong_hash_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var fixture = await CreateSnapshotFixtureAsync(root);

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                MetadataGenerator.ValidateTrainingSourceSnapshotAsync(
                    root, fixture.RelativePath, new string('A', 64), expectedReleaseRelevantFileCount: 1));

            Assert.Contains(MetadataGenerator.TrainingSourceSnapshotMismatchCode, exception.Message);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task MetadataGenerator_CreatesAndValidatesSnapshotThroughCanonicalSourceSet()
    {
        var root = Path.Combine(Path.GetTempPath(), $"slarisk_snapshot_generate_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);

        try
        {
            foreach (var relativePath in MetadataGenerator.ReleaseRelevantSourcePaths)
            {
                var fullPath = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                await File.WriteAllTextAsync(fullPath, $"fixture source: {relativePath}");
            }

            await RunGitAsync(root, "init");
            await RunGitAsync(root, "add --all");
            await RunGitAsync(root, "-c user.name=SnapshotTest -c user.email=testuser003@fixture-domain04.example.invalid commit -m snapshot");

            var created = await MetadataGenerator.CreateTrainingSourceSnapshotAsync(root);
            var validated = await MetadataGenerator.ValidateTrainingSourceSnapshotAsync(
                root,
                created.Path,
                created.Sha256);
            var integrity = await MetadataGenerator.ValidateTrainingSourceSnapshotIntegrityAsync(
                root,
                created.Path,
                created.Sha256);

            Assert.Equal(MetadataGenerator.ReleaseRelevantSourcePaths.Count, created.ExpectedReleaseRelevantFileCount);
            Assert.Equal(created.ExpectedReleaseRelevantFileCount, validated.VerifiedReleaseRelevantFileCount);
            Assert.Equal(created.SourceFilesSha256, validated.SourceFilesSha256);
            Assert.Equal(MetadataGenerator.ReleaseRelevantSourcePaths.Count, integrity.ReleaseRelevantFileCount);
            Assert.Equal("SNAPSHOT_INTEGRITY_VERIFIED", integrity.IntegrityStatus);
            Assert.Equal("NOT_CHECKED", integrity.SourceParityStatus);
            Assert.Equal(created.SourceFilesSha256, integrity.SourceFilesSha256);
            Assert.Equal(created.GitHead, created.CurrentGitHead);
            Assert.Equal(created.GitBranch, created.CurrentGitBranch);
            Assert.Equal(created.WorktreeDirty, created.CurrentWorktreeDirty);
            Assert.Equal("SOURCE_FILE_PARITY_VERIFIED", validated.FileParityStatus);
        }
        finally
        {
            DeleteTemporaryDirectory(root);
        }
    }

    [Fact]
    public async Task MetadataGenerator_PersistsSnapshotBindingSeparatelyFromCurrentGitProvenance()
    {
        var snapshotSha = new string('A', 64);
        var metadata = new ModelMetadata
        {
            Name = "snapshot-bound-model",
            TrainingSourceGitHead = "current-head",
            TrainingSourceGitBranch = "current-branch",
            TrainingSourceDirty = true,
            TrainingSourceFilesSha256 = new string('B', 64),
            TrainingSourceFileParityStatus = "SOURCE_FILE_PARITY_VERIFIED",
            TrainingSourceExpectedFileCount = 77,
            TrainingSourceVerifiedFileCount = 77,
            TrainingSourceSnapshotPath = "Diagnostics/ML/SlaRisk/release/source-snapshot/frozen.json",
            TrainingSourceSnapshotSha256 = snapshotSha,
            TrainingSourceSnapshotTimestampUtc = DateTimeOffset.Parse("2026-09-27T21:29:32Z"),
            TrainingSourceSnapshotStatus = "PRE_TRAINING_SOURCE_FREEZE_COMPLETE",
            TrainingSourceSnapshotGitHead = "frozen-head",
            TrainingSourceSnapshotGitBranch = "frozen-branch",
            TrainingSourceSnapshotDirty = true
        };
        var path = Path.Combine(Path.GetTempPath(), $"snapshot_binding_{Guid.NewGuid():N}.json");

        try
        {
            await MetadataGenerator.GenerateAndPersistMetadataAsync(metadata, path);
            var generated = JsonSerializer.Deserialize<ModelMetadata>(await File.ReadAllTextAsync(path))!;

            Assert.Equal("current-head", generated.TrainingSourceGitHead);
            Assert.Equal("frozen-head", generated.TrainingSourceSnapshotGitHead);
            Assert.Equal("current-branch", generated.TrainingSourceGitBranch);
            Assert.True(generated.TrainingSourceDirty);
            Assert.True(generated.TrainingSourceSnapshotDirty);
            Assert.Equal(snapshotSha, generated.TrainingSourceSnapshotSha256);
            Assert.Equal(metadata.TrainingSourceSnapshotPath, generated.TrainingSourceSnapshotPath);
            Assert.Equal(metadata.TrainingSourceSnapshotTimestampUtc, generated.TrainingSourceSnapshotTimestampUtc);
            Assert.Equal(metadata.TrainingSourceSnapshotStatus, generated.TrainingSourceSnapshotStatus);
            Assert.Equal(metadata.TrainingSourceFilesSha256, generated.TrainingSourceFilesSha256);
            Assert.Equal(metadata.TrainingSourceFileParityStatus, generated.TrainingSourceFileParityStatus);
            Assert.Equal(metadata.TrainingSourceExpectedFileCount, generated.TrainingSourceExpectedFileCount);
            Assert.Equal(metadata.TrainingSourceVerifiedFileCount, generated.TrainingSourceVerifiedFileCount);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    private static async Task<SnapshotFixture> CreateSnapshotFixtureAsync(
        string root,
        int? featureSchemaVersion = null,
        string? modelInputContractHash = null,
        int? featureCount = null,
        bool includeSecondFile = false)
    {
        var sourcePath = Path.Combine(root, "src", "TrainingSource.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(sourcePath)!);
        await File.WriteAllTextAsync(sourcePath, "pinned source");
        var files = new List<SnapshotSourceFile>
        {
            new("src/TrainingSource.cs",
                Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(sourcePath))))
        };

        if (includeSecondFile)
        {
            var secondSourcePath = Path.Combine(root, "src", "UnexpectedSource.cs");
            await File.WriteAllTextAsync(secondSourcePath, "unexpected source");
            files.Add(new("src/UnexpectedSource.cs",
                Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(secondSourcePath)))));
        }

        var manifest = new
        {
            TrainingSourceFreezeStatus = "PRE_TRAINING_SOURCE_FREEZE_COMPLETE",
            SnapshotTimestampUtc = "2026-09-27T21:29:32.1277765Z",
            GitHead = "8010916aa9dfafb593593e7b5e193a298972a565",
            GitBranch = "fix/ml-seed-auth-and-ml",
            WorktreeDirty = true,
            CanonicalContract = new
            {
                FeatureSchemaVersion = featureSchemaVersion ?? FeatureSchemaVersioning.GetVersion(typeof(SlaRiskData)),
                ModelInputContractHash = modelInputContractHash ?? FeatureSchemaVersioning.GetHash(typeof(SlaRiskData)),
                FeatureCount = featureCount ?? SlaRiskPipeline.FinalFeatureNames.Length,
                FeatureNames = SlaRiskPipeline.FinalFeatureNames,
                FeatureNamesSha256 = Convert.ToHexString(SHA256.HashData(
                    Encoding.UTF8.GetBytes(string.Join("|", SlaRiskPipeline.FinalFeatureNames))))
            },
            ReleaseRelevantFiles = files,
            SourceFilesSha256 = ComputeSourceFilesSha256(files),
            GitStatusInventory = Array.Empty<object>()
        };
        const string relativePath = "snapshot.json";
        var manifestPath = Path.Combine(root, relativePath);
        await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(manifest));
        var manifestSha = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(manifestPath)));
        return new SnapshotFixture(relativePath, manifestPath, manifestSha, sourcePath);
    }

    private static async Task RunGitAsync(string workingDirectory, string arguments)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "git",
                Arguments = arguments,
                WorkingDirectory = workingDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };
        process.StartInfo.Environment.Remove("GIT_CONFIG_COUNT");
        Assert.True(process.Start());
        var output = await process.StandardOutput.ReadToEndAsync();
        var error = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, $"git {arguments} failed: {output}{error}");
    }

    private sealed record SnapshotFixture(
        string RelativePath,
        string ManifestPath,
        string ManifestSha256,
        string SourcePath);

    private sealed record SnapshotSourceFile(string Path, string Sha256)
    {
        public bool ReleaseRelevant => true;
    }

    private static string ComputeSourceFilesSha256(IEnumerable<SnapshotSourceFile> files)
    {
        var value = string.Concat(files
            .OrderBy(file => file.Path, StringComparer.Ordinal)
            .Select(file => $"{file.Path}:{file.Sha256}\n"));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }

    private static void DeleteTemporaryDirectory(string path)
    {
        if (!Directory.Exists(path))
            return;

        foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(path, recursive: true);
    }

    [Fact]
    public async Task MetadataGenerator_DoesNotInventOrInheritMissingTrainingProvenance()
    {
        var path = Path.Combine(Path.GetTempPath(), $"snapshot_unbound_{Guid.NewGuid():N}.json");

        try
        {
            await MetadataGenerator.GenerateAndPersistMetadataAsync(
                new ModelMetadata { Name = "unbound-model" }, path);
            var generated = JsonSerializer.Deserialize<ModelMetadata>(await File.ReadAllTextAsync(path))!;

            Assert.Null(generated.TrainingSourceGitHead);
            Assert.Null(generated.TrainingSourceGitBranch);
            Assert.Null(generated.TrainingSourceDirty);
            Assert.Null(generated.TrainingSourceSnapshotPath);
            Assert.Null(generated.TrainingSourceSnapshotSha256);
            Assert.Null(generated.TrainingSourceSnapshotTimestampUtc);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [CanonicalModelArtifactFact]
    public void CurrentMetadataFiles_AreResolvedThroughTheCanonicalLocator()
    {
        var repoRoot = FindRepositoryRoot();
        var activeFiles = new[]
        {
            CurrentModelArtifactLocator.ResolveMetadataPath(repoRoot, "Satisfaction"),
            CurrentModelArtifactLocator.ResolveMetadataPath(repoRoot, "SlaRisk")
        };

        foreach (var path in activeFiles)
        {
            Assert.True(File.Exists(path), $"Expected current canonical metadata file to exist: {path}");

            var json = File.ReadAllText(path);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            Assert.True(root.TryGetProperty("MetadataSHA256", out var recordedProp), $"Missing MetadataSHA256 in {path}");
            Assert.True(root.TryGetProperty("FeatureNames", out var featureNamesProp) && featureNamesProp.ValueKind == JsonValueKind.Array && featureNamesProp.GetArrayLength() > 0, $"Missing feature contract in {path}");

            var recorded = recordedProp.GetString();
            var recomputed = MetadataGenerator.ComputeCanonicalMetadataHashFromJson(json);
            Assert.Equal(recomputed, recorded, ignoreCase: true);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyModelsBasePathUsesCanonicalModelsRoot(string? configuredPath)
    {
        var resolved = CurrentModelArtifactLocator.ResolveModelsBasePath(configuredPath);

        Assert.Equal(
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "Models")),
            resolved);
    }

    [Fact]
    public void CompareFeatureSchema_NormalizesOneHotSlotNamesFromArtifactEncoding()
    {
        var production = new[]
        {
            "CategorieIdEncoded",
            "Priorite",
            "CompanyIdEncoded",
            "InterventionIdEncoded",
            "AgentVelocity",
            "AgentOpenTickets"
        };

        var artifact = new[]
        {
            "CategorieIdEncoded.2",
            "CategorieIdEncoded.1",
            "Priorite",
            "CompanyIdEncoded.65",
            "InterventionIdEncoded.17",
            "AgentVelocity",
            "AgentOpenTickets"
        };

        var result = DatasetAuditHarness.CompareFeatureSchema(production, artifact, production, 1);

        Assert.True(result.Pass, string.Join(" | ", result.Differences));
    }
}
