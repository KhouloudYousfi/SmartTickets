using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using SmartTickets.Infrastructure.Data;

namespace SmartTickets.Api.Database;

public sealed record SeedDatabaseTarget(string Server, string Database);

public static class SeedDatabaseTargetGuard
{
    public const string AllowedServerEnvironmentVariable = "SMARTTICKETS_SEED_ALLOWED_SERVER";
    public const string AllowedDatabaseEnvironmentVariable = "SMARTTICKETS_SEED_ALLOWED_DATABASE";

    public static SeedDatabaseTarget FromEnvironment(
        IReadOnlyDictionary<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);

        var server = GetRequiredValue(environment, AllowedServerEnvironmentVariable);
        var database = GetRequiredValue(environment, AllowedDatabaseEnvironmentVariable);
        return new SeedDatabaseTarget(server, database);
    }

    public static bool IsAuthorizedTarget(
        string? actualServer,
        string? actualDatabase,
        SeedDatabaseTarget allowedTarget) =>
        !string.IsNullOrWhiteSpace(actualServer) &&
        !string.IsNullOrWhiteSpace(actualDatabase) &&
        string.Equals(actualServer, allowedTarget.Server, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(actualDatabase, allowedTarget.Database, StringComparison.OrdinalIgnoreCase);

    public static async Task EnsureAuthorizedTargetAsync(
        AppDbContext context,
        SeedDatabaseTarget allowedTarget,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(allowedTarget);

        var connection = context.Database.GetDbConnection();
        var wasClosed = connection.State != ConnectionState.Open;
        if (wasClosed)
        {
            await context.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT CONVERT(nvarchar(128), @@SERVERNAME), DB_NAME();";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ||
                !IsAuthorizedTarget(
                    reader.IsDBNull(0) ? null : reader.GetString(0),
                    reader.IsDBNull(1) ? null : reader.GetString(1),
                    allowedTarget))
            {
                throw new InvalidOperationException(
                    "Database seed refused: the connected SQL Server identity does not match the explicitly allowed target.");
            }
        }
        finally
        {
            if (wasClosed)
            {
                await context.Database.CloseConnectionAsync().ConfigureAwait(false);
            }
        }
    }

    private static string GetRequiredValue(
        IReadOnlyDictionary<string, string?> environment,
        string key)
    {
        if (!environment.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException(
                $"Database seed is disabled unless {AllowedServerEnvironmentVariable} and {AllowedDatabaseEnvironmentVariable} explicitly identify the permitted target.");
        }

        return value.Trim();
    }
}
