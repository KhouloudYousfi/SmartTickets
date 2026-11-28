using Microsoft.Extensions.Logging;

namespace SmartTickets.ML.Utilities;

public interface IModelFileSystem
{
    bool DirectoryExists(string path);
    void MoveDirectory(string source, string destination);
    void DeleteDirectory(string path, bool recursive);
}

public sealed class PhysicalModelFileSystem : IModelFileSystem
{
    public bool DirectoryExists(string path) => Directory.Exists(path);

    public void MoveDirectory(string source, string destination) => Directory.Move(source, destination);

    public void DeleteDirectory(string path, bool recursive) => Directory.Delete(path, recursive);
}

/// <summary>
/// Replaces a published model directory using best-effort rollback.
/// This is not a durable filesystem transaction: a crash between moves can still
/// leave an intermediate state, which callers must diagnose and recover from.
/// </summary>
public sealed class ModelDirectoryPublisher
{
    private readonly IModelFileSystem _fileSystem;
    private readonly ILogger _logger;

    public ModelDirectoryPublisher(IModelFileSystem fileSystem, ILogger logger)
    {
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public void Publish(string stagedDirectory, string targetDirectory)
        => Publish(stagedDirectory, targetDirectory, static () => { });

    public void Publish(string stagedDirectory, string targetDirectory, Action activatePublishedGeneration)
    {
        ArgumentNullException.ThrowIfNull(activatePublishedGeneration);
        var parentDirectory = Directory.GetParent(targetDirectory)?.FullName
            ?? throw new InvalidOperationException("The model target directory has no parent.");
        var backupDirectory = Path.Combine(parentDirectory, $".backup-{Guid.NewGuid():N}");
        var previousDirectoryMoved = false;
        var newDirectoryInstalled = false;

        try
        {
            if (_fileSystem.DirectoryExists(targetDirectory))
            {
                _fileSystem.MoveDirectory(targetDirectory, backupDirectory);
                previousDirectoryMoved = true;
            }

            _fileSystem.MoveDirectory(stagedDirectory, targetDirectory);
            newDirectoryInstalled = true;
            activatePublishedGeneration();

            if (_fileSystem.DirectoryExists(backupDirectory))
            {
                try
                {
                    _fileSystem.DeleteDirectory(backupDirectory, recursive: true);
                }
                catch (Exception cleanupException)
                {
                    _logger.LogWarning(
                        cleanupException,
                        "Le nouveau modele est publie mais le backup {BackupDirectory} n'a pas pu etre supprime.",
                        backupDirectory);
                }
            }
        }
        catch (Exception publicationException)
        {
            try
            {
                if (newDirectoryInstalled && _fileSystem.DirectoryExists(targetDirectory))
                    _fileSystem.DeleteDirectory(targetDirectory, recursive: true);

                if (previousDirectoryMoved && _fileSystem.DirectoryExists(backupDirectory))
                {
                    _fileSystem.MoveDirectory(backupDirectory, targetDirectory);
                }
            }
            catch (Exception rollbackException)
            {
                _logger.LogError(
                    rollbackException,
                    "Echec du rollback du modele {TargetDirectory}; backup residuel: {BackupDirectory}.",
                    targetDirectory,
                    backupDirectory);
                throw new IOException(
                    $"Publication or activation failed and rollback failed for '{targetDirectory}'. Backup remains at '{backupDirectory}'.",
                    new AggregateException(publicationException, rollbackException));
            }

            _logger.LogError(
                publicationException,
                "Echec de publication/activation du modele {TargetDirectory}; rollback effectue.",
                targetDirectory);

            throw;
        }
    }
}
