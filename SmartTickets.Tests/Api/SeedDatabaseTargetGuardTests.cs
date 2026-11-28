using SmartTickets.Api.Database;

namespace SmartTickets.Tests.Api;

public sealed class SeedDatabaseTargetGuardTests
{
    [Fact]
    public void FromEnvironment_requires_explicit_server_and_database()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            SeedDatabaseTargetGuard.FromEnvironment(new Dictionary<string, string?>()));

        Assert.Contains(
            SeedDatabaseTargetGuard.AllowedServerEnvironmentVariable,
            exception.Message,
            StringComparison.Ordinal);
        Assert.Contains(
            SeedDatabaseTargetGuard.AllowedDatabaseEnvironmentVariable,
            exception.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void FromEnvironment_trims_explicit_target_values()
    {
        var target = SeedDatabaseTargetGuard.FromEnvironment(
            new Dictionary<string, string?>
            {
                [SeedDatabaseTargetGuard.AllowedServerEnvironmentVariable] = " server ",
                [SeedDatabaseTargetGuard.AllowedDatabaseEnvironmentVariable] = " database "
            });

        Assert.Equal("server", target.Server);
        Assert.Equal("database", target.Database);
    }

    [Theory]
    [InlineData("SERVER", "DATABASE", true)]
    [InlineData("other", "DATABASE", false)]
    [InlineData("SERVER", "other", false)]
    [InlineData(null, "DATABASE", false)]
    [InlineData("SERVER", null, false)]
    public void IsAuthorizedTarget_requires_both_exact_target_parts(
        string? actualServer,
        string? actualDatabase,
        bool expected)
    {
        Assert.Equal(
            expected,
            SeedDatabaseTargetGuard.IsAuthorizedTarget(
                actualServer,
                actualDatabase,
                new SeedDatabaseTarget("server", "database")));
    }
}
