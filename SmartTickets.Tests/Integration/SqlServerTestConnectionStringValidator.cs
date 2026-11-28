using System.Net;
using System.Text;
using Microsoft.Data.SqlClient;

namespace SmartTickets.Tests.Integration;

internal static class SqlServerTestConnectionStringValidator
{
    public const string ApprovedDatabaseName = "SmartTickets_RefreshTokenTests";

    public static SqlConnectionStringBuilder Validate(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw InvalidTarget();
        }

        var suppliedTargetKeywords = EnsureNoAmbiguousTargetKeywords(connectionString);

        SqlConnectionStringBuilder builder;
        try
        {
            builder = new SqlConnectionStringBuilder(connectionString);
        }
        catch (ArgumentException exception)
        {
            throw new InvalidOperationException(
                "The SQL integration connection string is malformed or contains unsupported settings.",
                exception);
        }

        if (!suppliedTargetKeywords.Contains("Data Source")
            || !suppliedTargetKeywords.Contains("Initial Catalog")
            || !suppliedTargetKeywords.Contains("Encrypt")
            || !suppliedTargetKeywords.Contains("TrustServerCertificate")
            || !string.Equals(
                builder.InitialCatalog,
                ApprovedDatabaseName,
                StringComparison.Ordinal)
            || !IsLocalDataSource(builder.DataSource)
            || !builder.Encrypt
            || builder.TrustServerCertificate
            || !string.IsNullOrEmpty(builder.FailoverPartner)
            || !string.IsNullOrEmpty(builder.AttachDBFilename)
            || builder.UserInstance)
        {
            throw InvalidTarget();
        }

        return builder;
    }

    private static HashSet<string> EnsureNoAmbiguousTargetKeywords(string connectionString)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var keyword in ReadKeywords(connectionString))
        {
            var group = NormalizeTargetKeyword(keyword);
            if (group is null)
            {
                continue;
            }

            counts.TryGetValue(group, out var count);
            counts[group] = count + 1;
            if (counts[group] > 1)
            {
                throw InvalidTarget();
            }
        }

        return counts.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> ReadKeywords(string connectionString)
    {
        var segment = new StringBuilder();
        var quote = '\0';
        var inBraces = false;
        var valueStarted = false;
        var foundEquals = false;

        for (var index = 0; index <= connectionString.Length; index++)
        {
            var current = index == connectionString.Length ? ';' : connectionString[index];
            var next = index + 1 < connectionString.Length ? connectionString[index + 1] : '\0';

            if (quote != '\0')
            {
                segment.Append(current);
                if (current == quote)
                {
                    if (next == quote)
                    {
                        segment.Append(next);
                        index++;
                    }
                    else
                    {
                        quote = '\0';
                    }
                }

                continue;
            }

            if (inBraces)
            {
                segment.Append(current);
                if (current == '}' && next == '}')
                {
                    segment.Append(next);
                    index++;
                }
                else if (current == '}')
                {
                    inBraces = false;
                }

                continue;
            }

            if (current == '=' && !foundEquals)
            {
                foundEquals = true;
                segment.Append(current);
                continue;
            }

            if (foundEquals && !valueStarted && !char.IsWhiteSpace(current))
            {
                valueStarted = true;
                if (current is '\'' or '"')
                {
                    quote = current;
                }
                else if (current == '{')
                {
                    inBraces = true;
                }
            }

            if (current == ';')
            {
                var separator = segment.ToString().IndexOf('=');
                if (separator > 0)
                {
                    yield return segment.ToString(0, separator).Trim();
                }

                segment.Clear();
                valueStarted = false;
                foundEquals = false;
                continue;
            }

            segment.Append(current);
        }
    }

    private static string? NormalizeTargetKeyword(string keyword)
    {
        var normalized = new string(keyword
            .Where(character => !char.IsWhiteSpace(character) && character is not '_' and not '-')
            .Select(char.ToLowerInvariant)
            .ToArray());

        return normalized switch
        {
            "datasource" or "server" or "address" or "addr" or "networkaddress" => "Data Source",
            "initialcatalog" or "database" => "Initial Catalog",
            "encrypt" or "encryption" => "Encrypt",
            "trustservercertificate" => "TrustServerCertificate",
            "failoverpartner" => "Failover Partner",
            "attachdbfilename" or "extendedproperties" or "initialfilename" => "AttachDbFilename",
            "userinstance" => "User Instance",
            _ => null
        };
    }

    private static bool IsLocalDataSource(string dataSource)
    {
        var source = dataSource.Trim();
        if (source.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase))
        {
            source = source[4..];
        }
        else if (source.StartsWith("np:", StringComparison.OrdinalIgnoreCase)
            || source.StartsWith("lpc:", StringComparison.OrdinalIgnoreCase)
            || source.StartsWith("admin:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.Equals(source, @"(localdb)\MSSQLLocalDB", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var portSeparator = source.LastIndexOf(',');
        if (portSeparator >= 0)
        {
            var portText = source[(portSeparator + 1)..].Trim();
            if (!int.TryParse(portText, out var port) || port is < 1 or > 65535)
            {
                return false;
            }

            source = source[..portSeparator].Trim();
        }

        var instanceSeparator = source.IndexOf('\\');
        var host = instanceSeparator < 0 ? source : source[..instanceSeparator];
        if (instanceSeparator >= 0)
        {
            var instance = source[(instanceSeparator + 1)..];
            if (instance.Length == 0
                || instance.Contains('\\')
                || instance.Any(character =>
                    !char.IsAsciiLetterOrDigit(character) && character is not '_' and not '$' and not '-' and not '.'))
            {
                return false;
            }
        }

        host = host.Trim('[', ']');
        if (string.Equals(host, ".", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "(local)", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address);
    }

    private static InvalidOperationException InvalidTarget() =>
        new(
            $"SQL integration tests require an explicitly encrypted local SQL Server target, certificate validation, and the exact database name '{ApprovedDatabaseName}' without alternate targets.");
}
