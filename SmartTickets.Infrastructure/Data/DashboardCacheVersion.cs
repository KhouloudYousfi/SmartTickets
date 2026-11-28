using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace SmartTickets.Infrastructure.Data;

internal static class DashboardCacheVersion
{
    private static readonly ConcurrentDictionary<string, long> Versions = new();

    public static long Current(DbContext context) =>
        Versions.GetOrAdd(GetIdentity(context), 0);

    public static void Invalidate(DbContext context) =>
        Versions.AddOrUpdate(GetIdentity(context), 1, static (_, current) => current + 1);

    private static string GetIdentity(DbContext context)
    {
        var provider = context.Database.ProviderName ?? "unknown-provider";
        var connectionString = provider == "Microsoft.EntityFrameworkCore.SqlServer"
            ? context.Database.GetConnectionString()
            : null;
        if (connectionString is null)
            return $"{provider}:{context.ContextId.InstanceId}";

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(connectionString)));
        return $"{provider}:{hash}";
    }
}
