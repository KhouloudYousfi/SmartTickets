using Microsoft.Data.SqlClient;

namespace SmartTickets.Api.DependencyInjection;

public static class LocalhostDbHelpdeskConnectionPolicy
{
    public static string Validate(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:DefaultConnection must specify a SQL Server data source and database.");
        }

        var builder = new SqlConnectionStringBuilder(connectionString);
        if (string.IsNullOrWhiteSpace(builder.DataSource)
            || string.IsNullOrWhiteSpace(builder.InitialCatalog)
            || !string.IsNullOrWhiteSpace(builder.AttachDBFilename))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:DefaultConnection must specify a SQL Server data source and database without an attached database file.");
        }

        return connectionString;
    }
}
