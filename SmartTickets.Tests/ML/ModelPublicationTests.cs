using Microsoft.Extensions.Logging.Abstractions;
using SmartTickets.ML.Utilities;

namespace SmartTickets.Tests.ML;

public sealed class ModelPublicationTests
{
    [Fact]
    public void Publish_CompletesReplacementAndBackupCleanup()
    {
        var fileSystem = new FakeModelFileSystem("target", "staged");
        var publisher = new ModelDirectoryPublisher(fileSystem, NullLogger.Instance);

        publisher.Publish(@"C:\models\staged", @"C:\models\current");

        Assert.Contains(@"C:\models\current", fileSystem.Directories);
        Assert.DoesNotContain(fileSystem.Directories, path => path.Contains(".backup-", StringComparison.Ordinal));
        Assert.Equal(2, fileSystem.MoveCount);
        Assert.Equal(1, fileSystem.DeleteCount);
    }

    [Fact]
    public void Publish_WhenMovingPreviousDirectoryFails_PropagatesAndLeavesCandidateUninstalled()
    {
        var fileSystem = new FakeModelFileSystem("target", "staged") { FailMoveAt = 1 };
        var publisher = new ModelDirectoryPublisher(fileSystem, NullLogger.Instance);

        Assert.Throws<IOException>(() => publisher.Publish(@"C:\models\staged", @"C:\models\current"));
        Assert.Contains(@"C:\models\current", fileSystem.Directories);
        Assert.Contains(@"C:\models\staged", fileSystem.Directories);
    }

    [Fact]
    public void Publish_WhenInstallingCandidateFails_RollsBackPreviousDirectory()
    {
        var fileSystem = new FakeModelFileSystem("target", "staged") { FailMoveAt = 2 };
        var publisher = new ModelDirectoryPublisher(fileSystem, NullLogger.Instance);

        Assert.Throws<IOException>(() => publisher.Publish(@"C:\models\staged", @"C:\models\current"));
        Assert.Contains(@"C:\models\current", fileSystem.Directories);
        Assert.Contains(@"C:\models\staged", fileSystem.Directories);
        Assert.Equal(3, fileSystem.MoveCount);
    }

    [Fact]
    public void Publish_WhenInstallationFailsAndRollbackSucceeds_RethrowsOriginalException()
    {
        var originalException = new IOException("candidate installation failed");
        var fileSystem = new FakeModelFileSystem("target", "staged")
        {
            MoveFailure = originalException,
            FailMoveAt = 2
        };
        var publisher = new ModelDirectoryPublisher(fileSystem, NullLogger.Instance);

        var exception = Assert.Throws<IOException>(
            () => publisher.Publish(@"C:\models\staged", @"C:\models\current"));

        Assert.Same(originalException, exception);
        Assert.Contains(@"C:\models\current", fileSystem.Directories);
    }

    [Fact]
    public void Publish_WhenRollbackFails_ReportsResidualState()
    {
        var fileSystem = new FakeModelFileSystem("target", "staged")
        {
            FailMoveAt = 2,
            FailMoveAfter = 2
        };
        var publisher = new ModelDirectoryPublisher(fileSystem, NullLogger.Instance);

        var exception = Assert.Throws<IOException>(
            () => publisher.Publish(@"C:\models\staged", @"C:\models\current"));

        Assert.Contains("rollback failed", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(@"C:\models\current", fileSystem.Directories);
    }

    [Fact]
    public void Publish_WhenBackupCleanupFails_KeepsNewPublicationSuccessful()
    {
        var fileSystem = new FakeModelFileSystem("target", "staged") { FailDelete = true };
        var publisher = new ModelDirectoryPublisher(fileSystem, NullLogger.Instance);

        publisher.Publish(@"C:\models\staged", @"C:\models\current");

        Assert.Contains(@"C:\models\current", fileSystem.Directories);
        Assert.Contains(fileSystem.Directories, path => path.Contains(".backup-", StringComparison.Ordinal));
    }

    private sealed class FakeModelFileSystem : IModelFileSystem
    {
        public HashSet<string> Directories { get; } = new(StringComparer.OrdinalIgnoreCase);
        public int MoveCount { get; private set; }
        public int DeleteCount { get; private set; }
        public int? FailMoveAt { get; init; }
        public int? FailMoveAfter { get; init; }
        public bool FailDelete { get; init; }
        public IOException? MoveFailure { get; init; }

        public FakeModelFileSystem(string targetState, string stagedState)
        {
            Directories.Add(@"C:\models\current");
            Directories.Add(@"C:\models\staged");
        }

        public bool DirectoryExists(string path) => Directories.Contains(path);

        public void MoveDirectory(string source, string destination)
        {
            MoveCount++;
            if (FailMoveAt == MoveCount || (FailMoveAfter.HasValue && MoveCount >= FailMoveAfter.Value))
                throw MoveFailure ?? new IOException($"Injected move failure at {MoveCount}.");
            if (!Directories.Remove(source))
                throw new DirectoryNotFoundException(source);
            if (!Directories.Add(destination))
                throw new IOException($"Destination already exists: {destination}");
        }

        public void DeleteDirectory(string path, bool recursive)
        {
            DeleteCount++;
            if (FailDelete)
                throw new IOException("Injected cleanup failure.");
            if (!Directories.Remove(path))
                throw new DirectoryNotFoundException(path);
        }
    }
}
