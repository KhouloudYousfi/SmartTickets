using System.Reflection;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SmartTickets.Infrastructure.Data;
using SmartTickets.ML.Interfaces;

namespace SmartTickets.Api.Controllers;

[ApiController]
[Route("api/diagnostics")]
[NonController]
public sealed class RuntimeDiagnosticsController : ControllerBase
{
    private const string ValidationDatabaseName = "db_helpdesk_dashboard_validation_20261003";
    private readonly AppDbContext _dbContext;
    private readonly IWebHostEnvironment _environment;
    private readonly IModelProvider _modelProvider;

    public RuntimeDiagnosticsController(
        AppDbContext dbContext,
        IWebHostEnvironment environment,
        IModelProvider modelProvider)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _environment = environment ?? throw new ArgumentNullException(nameof(environment));
        _modelProvider = modelProvider ?? throw new ArgumentNullException(nameof(modelProvider));
    }

    [HttpGet("runtime-identity")]
    public async Task<IActionResult> GetRuntimeIdentity(CancellationToken cancellationToken)
    {
        if (!_environment.IsDevelopment())
        {
            return NotFound();
        }

        var connection = _dbContext.Database.GetDbConnection();
        if (!string.Equals(connection.Database, ValidationDatabaseName, StringComparison.OrdinalIgnoreCase))
        {
            return Conflict(new
            {
                error = "Validation runtime is not configured for the approved database.",
                configuredDatabase = connection.Database,
                processId = Environment.ProcessId
            });
        }

        await _dbContext.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT DB_NAME(), @@SERVERNAME";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new
                {
                    error = "The runtime identity query returned no row.",
                    processId = Environment.ProcessId
                });
            }

            var databaseName = reader.GetString(0);
            var serverName = reader.GetString(1);
            if (!string.Equals(databaseName, ValidationDatabaseName, StringComparison.OrdinalIgnoreCase))
            {
                return Conflict(new
                {
                    error = "The connected database does not match the approved validation database.",
                    databaseName,
                    serverName,
                    processId = Environment.ProcessId
                });
            }

            var assembly = Assembly.GetExecutingAssembly();
            var assemblyPath = assembly.Location;
            await using var assemblyStream = System.IO.File.OpenRead(assemblyPath);
            var assemblyHash = Convert.ToHexString(
                await SHA256.HashDataAsync(assemblyStream, cancellationToken).ConfigureAwait(false));
            var modelIdentities = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var modelName in new[] { "SlaRisk", "Satisfaction" })
            {
                await _modelProvider.GetModelAsync(modelName).ConfigureAwait(false);
                var metadata = _modelProvider.GetMetadata(modelName);
                if (metadata is null)
                {
                    return StatusCode(StatusCodes.Status503ServiceUnavailable, new
                    {
                        error = $"Loaded model metadata is unavailable for '{modelName}'.",
                        databaseName,
                        serverName,
                        processId = Environment.ProcessId
                    });
                }

                var modelPath = Path.IsPathRooted(metadata.ModelPath)
                    ? metadata.ModelPath
                    : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, metadata.ModelPath));
                if (!System.IO.File.Exists(modelPath))
                {
                    return StatusCode(StatusCodes.Status503ServiceUnavailable, new
                    {
                        error = $"The loaded model artifact is missing for '{modelName}'.",
                        modelName,
                        databaseName,
                        serverName,
                        processId = Environment.ProcessId
                    });
                }

                await using var modelStream = System.IO.File.OpenRead(modelPath);
                var artifactSha256 = Convert.ToHexString(
                    await SHA256.HashDataAsync(modelStream, cancellationToken).ConfigureAwait(false));
                if (!string.Equals(
                        artifactSha256,
                        metadata.FileHashSha256,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return Conflict(new
                    {
                        error = $"The on-disk model artifact does not match the loaded model identity for '{modelName}'.",
                        modelName,
                        loadedArtifactSha256 = metadata.FileHashSha256,
                        onDiskArtifactSha256 = artifactSha256,
                        databaseName,
                        serverName,
                        processId = Environment.ProcessId
                    });
                }

                modelIdentities[modelName] = new
                {
                    isLoaded = metadata.IsLoaded,
                    metadataVersion = metadata.Version,
                    featureSchemaVersion = metadata.FeatureSchemaVersion,
                    featureCount = metadata.FeatureCount,
                    modelInputContractHash = metadata.ModelInputContractHash,
                    metadataSha256 = metadata.MetadataSHA256,
                    loadedArtifactSha256 = artifactSha256
                };
            }

            return Ok(new
            {
                databaseName,
                serverName,
                environment = _environment.EnvironmentName,
                processId = Environment.ProcessId,
                sourceCommit = Environment.GetEnvironmentVariable("SMARTTICKETS_CODE_COMMIT") ?? "not-embedded",
                assemblyName = assembly.GetName().Name,
                assemblyVersion = assembly.GetName().Version?.ToString(),
                assemblyPath,
                assemblySha256 = assemblyHash,
                models = modelIdentities,
                dataSource = connection.DataSource,
                configuredDatabase = connection.Database,
                capturedAtUtc = DateTimeOffset.UtcNow
            });
        }
        finally
        {
            await _dbContext.Database.CloseConnectionAsync().ConfigureAwait(false);
        }
    }
}
