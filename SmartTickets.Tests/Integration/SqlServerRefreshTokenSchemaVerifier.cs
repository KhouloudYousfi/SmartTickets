using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using SmartTickets.Infrastructure.Data;

namespace SmartTickets.Tests.Integration;

internal static class SqlServerRefreshTokenSchemaVerifier
{
    private static readonly IReadOnlyList<ColumnContract> RequiredColumns =
    [
        new("AppUsers", "Id", "int", 4, false, true),
        new("AppUsers", "Nom", "nvarchar", 400, false, false),
        new("AppUsers", "Prenom", "nvarchar", 400, false, false),
        new("AppUsers", "Email", "nvarchar", 400, false, false),
        new("AppUsers", "MotDePasseHash", "nvarchar", 510, true, false),
        new("AppUsers", "AuthProvider", "int", 4, false, false),
        new("AppUsers", "MicrosoftId", "nvarchar", 200, true, false),
        new("AppUsers", "MicrosoftTenantId", "nvarchar", 200, true, false),
        new("AppUsers", "IsEmailVerified", "bit", 1, false, false),
        new("AppUsers", "IsActive", "bit", 1, false, false),
        new("AppUsers", "CreatedAt", "datetime2", 8, false, false, 7),
        new("AppUsers", "UpdatedAt", "datetime2", 8, true, false, 7),
        new("AppUsers", "LastLoginAt", "datetime2", 8, true, false, 7),
        new("RefreshTokens", "Id", "int", 4, false, true),
        new("RefreshTokens", "UserId", "int", 4, false, false),
        new("RefreshTokens", "TokenHash", "nvarchar", 128, false, false),
        new("RefreshTokens", "ExpiresAt", "datetime2", 8, false, false, 7),
        new("RefreshTokens", "CreatedAt", "datetime2", 8, false, false, 7),
        new("RefreshTokens", "RevokedAt", "datetime2", 8, true, false, 7),
        new("RefreshTokens", "ReplacedByTokenHash", "nvarchar", 128, true, false),
        new("RefreshTokens", "IpAddress", "nvarchar", 90, true, false),
        new("RefreshTokens", "UserAgent", "nvarchar", 1000, true, false)
    ];

    private static readonly IReadOnlyList<IndexContract> RequiredIndexes =
    [
        new("AppUsers", "PK_AppUsers", true, true, false, null, ["Id"]),
        new("AppUsers", "IX_AppUsers_Email", true, false, false, null, ["Email"]),
        new("AppUsers", "IX_AppUsers_MicrosoftId", true, false, false, "MicrosoftIdISNOTNULL", ["MicrosoftId"]),
        new("RefreshTokens", "PK_RefreshTokens", true, true, false, null, ["Id"]),
        new("RefreshTokens", "IX_RefreshTokens_TokenHash", true, false, false, null, ["TokenHash"]),
        new("RefreshTokens", "IX_RefreshTokens_UserId", false, false, false, null, ["UserId"])
    ];

    private static readonly IReadOnlyList<ForeignKeyContract> RequiredForeignKeys =
    [
        new(
            "FK_RefreshTokens_AppUsers_UserId",
            "RefreshTokens",
            "UserId",
            "AppUsers",
            "Id",
            "CASCADE",
            false,
            false)
    ];

    public static async Task VerifyAsync(AppDbContext context)
    {
        await context.Database.OpenConnectionAsync();
        var connection = context.Database.GetDbConnection();

        var actualColumns = await ReadColumnsAsync(connection);
        var invalidColumns = RequiredColumns
            .Where(expected =>
                !actualColumns.TryGetValue((expected.Table, expected.Name), out var actual)
                || !ColumnMatches(expected, actual))
            .Select(expected => $"{expected.Table}.{expected.Name}")
            .ToArray();
        if (invalidColumns.Length > 0)
        {
            throw new InvalidOperationException(
                $"The dedicated test database is missing or has incompatible refresh-token schema columns: {string.Join(", ", invalidColumns)}. No schema changes were applied.");
        }

        var actualIndexes = await ReadIndexesAsync(connection);
        var invalidIndexes = RequiredIndexes
            .Where(expected =>
                !actualIndexes.TryGetValue((expected.Table, expected.Name), out var actual)
                || !IndexMatches(expected, actual))
            .Select(expected => $"{expected.Table}.{expected.Name}")
            .ToArray();
        if (invalidIndexes.Length > 0)
        {
            throw new InvalidOperationException(
                $"The dedicated test database is missing or has incompatible refresh-token keys or indexes: {string.Join(", ", invalidIndexes)}. No schema changes were applied.");
        }

        var actualForeignKeys = await ReadForeignKeysAsync(connection);
        var invalidForeignKeys = RequiredForeignKeys
            .Where(expected =>
                !actualForeignKeys.TryGetValue(expected.Name, out var actual)
                || actual != expected)
            .Select(expected => expected.Name)
            .ToArray();
        if (invalidForeignKeys.Length > 0)
        {
            throw new InvalidOperationException(
                $"The dedicated test database is missing or has incompatible refresh-token relationships: {string.Join(", ", invalidForeignKeys)}. No schema changes were applied.");
        }
    }

    private static async Task<Dictionary<(string Table, string Name), ColumnContract>> ReadColumnsAsync(
        DbConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT t.name, c.name, ty.name, c.max_length, c.is_nullable, c.is_identity, c.scale
            FROM sys.tables AS t
            INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id
            INNER JOIN sys.columns AS c ON c.object_id = t.object_id
            INNER JOIN sys.types AS ty ON ty.user_type_id = c.user_type_id
            WHERE s.name = N'dbo'
              AND t.name IN (N'AppUsers', N'RefreshTokens');
            """;

        var columns = new Dictionary<(string Table, string Name), ColumnContract>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var actual = new ColumnContract(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt16(3),
                reader.GetBoolean(4),
                reader.GetBoolean(5),
                reader.GetByte(6));
            columns.Add((actual.Table, actual.Name), actual);
        }

        return columns;
    }

    private static async Task<Dictionary<(string Table, string Name), IndexContract>> ReadIndexesAsync(
        DbConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT t.name, i.name, i.is_unique, i.is_primary_key, i.is_disabled, i.filter_definition,
                   c.name, ic.key_ordinal
            FROM sys.tables AS t
            INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id
            INNER JOIN sys.indexes AS i ON i.object_id = t.object_id
            INNER JOIN sys.index_columns AS ic
                ON ic.object_id = i.object_id AND ic.index_id = i.index_id
            INNER JOIN sys.columns AS c
                ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            WHERE s.name = N'dbo'
              AND t.name IN (N'AppUsers', N'RefreshTokens')
              AND i.is_hypothetical = 0
              AND ic.is_included_column = 0
              AND ic.key_ordinal > 0
            ORDER BY t.name, i.name, ic.key_ordinal;
            """;

        var indexes = new Dictionary<(string Table, string Name), IndexBuilder>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var key = (reader.GetString(0), reader.GetString(1));
            if (!indexes.TryGetValue(key, out var builder))
            {
                var filter = reader.IsDBNull(5) ? null : NormalizeFilter(reader.GetString(5));
                builder = new IndexBuilder(
                    key.Item1,
                    key.Item2,
                    reader.GetBoolean(2),
                    reader.GetBoolean(3),
                    reader.GetBoolean(4),
                    filter);
                indexes.Add(key, builder);
            }

            builder.Columns.Add(reader.GetString(6));
        }

        return indexes.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.ToContract());
    }

    private static async Task<Dictionary<string, ForeignKeyContract>> ReadForeignKeysAsync(
        DbConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT fk.name, parentTable.name, parentColumn.name,
                   referencedTable.name, referencedColumn.name,
                   fk.delete_referential_action_desc, fk.is_disabled, fk.is_not_trusted
            FROM sys.foreign_keys AS fk
            INNER JOIN sys.tables AS parentTable ON parentTable.object_id = fk.parent_object_id
            INNER JOIN sys.schemas AS parentSchema ON parentSchema.schema_id = parentTable.schema_id
            INNER JOIN sys.foreign_key_columns AS fkc ON fkc.constraint_object_id = fk.object_id
            INNER JOIN sys.columns AS parentColumn
                ON parentColumn.object_id = fkc.parent_object_id
               AND parentColumn.column_id = fkc.parent_column_id
            INNER JOIN sys.tables AS referencedTable ON referencedTable.object_id = fk.referenced_object_id
            INNER JOIN sys.schemas AS referencedSchema ON referencedSchema.schema_id = referencedTable.schema_id
            INNER JOIN sys.columns AS referencedColumn
                ON referencedColumn.object_id = fkc.referenced_object_id
               AND referencedColumn.column_id = fkc.referenced_column_id
            WHERE parentSchema.name = N'dbo'
              AND referencedSchema.name = N'dbo'
              AND parentTable.name = N'RefreshTokens';
            """;

        var foreignKeys = new Dictionary<string, ForeignKeyContract>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var foreignKey = new ForeignKeyContract(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetBoolean(6),
                reader.GetBoolean(7));
            foreignKeys.Add(foreignKey.Name, foreignKey);
        }

        return foreignKeys;
    }

    private static bool ColumnMatches(ColumnContract expected, ColumnContract actual) =>
        string.Equals(expected.DataType, actual.DataType, StringComparison.OrdinalIgnoreCase)
        && expected.MaxLength == actual.MaxLength
        && expected.IsNullable == actual.IsNullable
        && expected.IsIdentity == actual.IsIdentity
        && (expected.Scale is null || expected.Scale == actual.Scale);

    private static bool IndexMatches(IndexContract expected, IndexContract actual) =>
        expected.IsUnique == actual.IsUnique
        && expected.IsPrimaryKey == actual.IsPrimaryKey
        && expected.IsDisabled == actual.IsDisabled
        && string.Equals(expected.Filter, actual.Filter, StringComparison.OrdinalIgnoreCase)
        && expected.Columns.SequenceEqual(actual.Columns, StringComparer.Ordinal);

    private static string NormalizeFilter(string filter) =>
        new(filter
            .Where(character => character != '['
                && character != ']'
                && character != '('
                && character != ')'
                && !char.IsWhiteSpace(character))
            .Select(char.ToUpperInvariant)
            .ToArray());

    private sealed record ColumnContract(
        string Table,
        string Name,
        string DataType,
        short MaxLength,
        bool IsNullable,
        bool IsIdentity,
        byte? Scale = null);

    private sealed record IndexContract(
        string Table,
        string Name,
        bool IsUnique,
        bool IsPrimaryKey,
        bool IsDisabled,
        string? Filter,
        IReadOnlyList<string> Columns);

    private sealed record ForeignKeyContract(
        string Name,
        string Table,
        string Column,
        string ReferencedTable,
        string ReferencedColumn,
        string DeleteAction,
        bool IsDisabled,
        bool IsNotTrusted);

    private sealed class IndexBuilder(
        string table,
        string name,
        bool isUnique,
        bool isPrimaryKey,
        bool isDisabled,
        string? filter)
    {
        public List<string> Columns { get; } = [];

        public IndexContract ToContract() =>
            new(table, name, isUnique, isPrimaryKey, isDisabled, filter, Columns);
    }
}
