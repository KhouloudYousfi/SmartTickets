using SmartTickets.Infrastructure.Services;

namespace SmartTickets.Tests.Auth;

public sealed class LocalPasswordHasherTests
{
    [Fact]
    public void Verify_RejectsBcryptHashesBelowSafeWorkFactor()
    {
        var lowCostHash = BCrypt.Net.BCrypt.HashPassword("Password123!", workFactor: 4);

        Assert.False(LocalPasswordHasher.Verify("Password123!", lowCostHash));
    }

    [Fact]
    public void Verify_RejectsBcryptHashesAboveSafeWorkFactor()
    {
        var safeCostHash = BCrypt.Net.BCrypt.HashPassword("Password123!", workFactor: 11);
        var highCostHash = string.Concat(safeCostHash.AsSpan(0, 4), "17", safeCostHash.AsSpan(6));

        Assert.False(LocalPasswordHasher.Verify("Password123!", highCostHash));
    }

    [Fact]
    public void Verify_RejectsPasswordsOverBcryptByteLimit()
    {
        var hash = BCrypt.Net.BCrypt.HashPassword("Password123!", workFactor: 11);

        Assert.False(LocalPasswordHasher.Verify(new string('a', 73), hash));
    }
}
