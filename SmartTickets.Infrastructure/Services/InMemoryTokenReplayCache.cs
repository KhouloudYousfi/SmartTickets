using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.IdentityModel.Tokens;

namespace SmartTickets.Infrastructure.Services;

public sealed class InMemoryTokenReplayCache : ITokenReplayCache
{
    private readonly IMemoryCache _cache;
    private readonly TimeSpan _clockSkew;
    private readonly object _gate = new();

    public InMemoryTokenReplayCache(IMemoryCache cache, TimeSpan clockSkew)
    {
        ArgumentNullException.ThrowIfNull(cache);
        if (clockSkew < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(clockSkew));
        }

        _cache = cache;
        _clockSkew = clockSkew;
    }

    public bool TryAdd(string securityToken, DateTime expiresOn)
    {
        var key = GetFingerprintKey(securityToken);
        var expiresAt = expiresOn.ToUniversalTime().Add(_clockSkew);
        if (expiresAt <= DateTimeOffset.UtcNow)
        {
            return false;
        }

        lock (_gate)
        {
            if (_cache.TryGetValue(key, out _))
            {
                return false;
            }

            _cache.Set(
                key,
                true,
                new MemoryCacheEntryOptions
                {
                    AbsoluteExpiration = expiresAt
                });
            return true;
        }
    }

    public bool TryFind(string securityToken)
    {
        var key = GetFingerprintKey(securityToken);
        lock (_gate)
        {
            return _cache.TryGetValue(key, out _);
        }
    }

    private static string GetFingerprintKey(string securityToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(securityToken);
        var fingerprint = SHA256.HashData(Encoding.UTF8.GetBytes(securityToken));
        return $"microsoft-id-token-replay:{Convert.ToHexString(fingerprint)}";
    }
}
