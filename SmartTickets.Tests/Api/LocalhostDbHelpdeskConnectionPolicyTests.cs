using SmartTickets.Api.DependencyInjection;

namespace SmartTickets.Tests.Api;

public sealed class LocalhostDbHelpdeskConnectionPolicyTests
{
    [Fact]
    public void Validate_AcceptsLocalhostHelpdeskDatabase()
    {
        const string connectionString =
            "Server=localhost;Database=db_helpdesk;Integrated Security=True;TrustServerCertificate=True";

        Assert.Equal(
            connectionString,
            LocalhostDbHelpdeskConnectionPolicy.Validate(connectionString));
    }

    [Fact]
    public void Validate_AcceptsExternallyConfiguredCompanySqlServer()
    {
        const string connectionString =
            "Server=tcp:helpdesk.internal,1433;Database=HelpDesk;Integrated Security=True;Encrypt=True;TrustServerCertificate=False";

        Assert.Equal(
            connectionString,
            LocalhostDbHelpdeskConnectionPolicy.Validate(connectionString));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Database=db_helpdesk;Integrated Security=True")]
    [InlineData("Server=localhost;Integrated Security=True")]
    [InlineData("Server=localhost;Database=db_helpdesk;Integrated Security=True;AttachDbFilename=data.mdf")]
    public void Validate_RejectsMissingSqlTargetOrAttachedDatabase(string connectionString)
    {
        Assert.Throws<InvalidOperationException>(
            () => LocalhostDbHelpdeskConnectionPolicy.Validate(connectionString));
    }
}
