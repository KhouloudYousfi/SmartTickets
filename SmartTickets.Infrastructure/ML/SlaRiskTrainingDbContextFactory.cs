using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SmartTickets.Infrastructure.Data;

namespace SmartTickets.Infrastructure.ML;

public sealed class SlaRiskTrainingDbContextFactory
{
    public const string RequiredLocalhostDataSource = "localhost";
    public const string RequiredDatabase = "db_helpdesk";

    private readonly SlaRiskTrainingTarget _target;

    public SlaRiskTrainingTarget Target => _target;

    public SlaRiskTrainingDbContextFactory(
        SlaRiskTrainingTarget target = SlaRiskTrainingTarget.Localhost)
    {
        if (!Enum.IsDefined(target))
            throw new ArgumentOutOfRangeException(nameof(target));

        _target = target;
    }

    public async Task<AppDbContext> CreateVerifiedContextAsync(CancellationToken cancellationToken = default)
    {
        var connectionString = CreateConnectionString(_target);
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT
                CONVERT(nvarchar(128), @@SERVERNAME),
                CONVERT(nvarchar(128), SERVERPROPERTY('MachineName')),
                CONVERT(nvarchar(128), SERVERPROPERTY('InstanceName')),
                DB_NAME();
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("SlaRisk training SQL target guard returned no row.");
        }

        var serverName = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
        var machineName = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
        var instanceName = reader.IsDBNull(2) ? null : reader.GetString(2);
        var database = reader.IsDBNull(3) ? string.Empty : reader.GetString(3);
        ValidateSource(
            _target,
            connection.DataSource,
            database,
            serverName,
            machineName,
            instanceName,
            Environment.MachineName);

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        return new AppDbContext(options);
    }

    public static void ValidateSource(
        SlaRiskTrainingTarget target,
        string dataSource,
        string database,
        string serverName,
        string machineName,
        string? instanceName,
        string expectedMachineName)
    {
        var databaseMatches = string.Equals(database, RequiredDatabase, StringComparison.Ordinal);
        var valid = target switch
        {
            SlaRiskTrainingTarget.Localhost =>
                string.Equals(dataSource, RequiredLocalhostDataSource, StringComparison.OrdinalIgnoreCase)
                && databaseMatches
                && !string.IsNullOrWhiteSpace(serverName)
                && string.Equals(serverName, machineName, StringComparison.OrdinalIgnoreCase)
                && string.Equals(machineName, expectedMachineName, StringComparison.OrdinalIgnoreCase)
                && instanceName is null,
            _ => false
        };

        if (!valid)
        {
            throw new InvalidOperationException(
                $"SlaRisk training SQL target rejected for {target}. "
                + $"Expected {RequiredLocalhostDataSource}/{RequiredDatabase} with its required instance identity; "
                + $"found {dataSource}/{database}, server '{serverName}', machine '{machineName}', "
                + $"instance '{instanceName ?? "<NULL>"}'.");
        }
    }

    public static string CreateConnectionString(
        SlaRiskTrainingTarget target = SlaRiskTrainingTarget.Localhost)
    {
        var dataSource = target switch
        {
            SlaRiskTrainingTarget.Localhost => RequiredLocalhostDataSource,
            _ => throw new ArgumentOutOfRangeException(nameof(target))
        };

        return new SqlConnectionStringBuilder
        {
            DataSource = dataSource,
            InitialCatalog = RequiredDatabase,
            IntegratedSecurity = true,
            TrustServerCertificate = true,
            ApplicationIntent = Microsoft.Data.SqlClient.ApplicationIntent.ReadOnly,
            ConnectTimeout = 30,
            ApplicationName = "SmartTickets.SlaRiskTraining"
        }.ConnectionString;
    }
}

public enum SlaRiskTrainingTarget
{
    Localhost
}
