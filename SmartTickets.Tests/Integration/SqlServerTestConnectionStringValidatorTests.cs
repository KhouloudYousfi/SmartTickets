namespace SmartTickets.Tests.Integration;

public sealed class SqlServerTestConnectionStringValidatorTests
{
    private static string ValidLocalConnectionString =>
        $"Data Source=localhost;Initial Catalog={SqlServerTestConnectionStringValidator.ApprovedDatabaseName};Integrated Security=True;Encrypt=True;TrustServerCertificate=False";

    [Fact]
    public void Validate_AcceptsEncryptedLocalServerWithCertificateValidation()
    {
        var result = SqlServerTestConnectionStringValidator.Validate(ValidLocalConnectionString);

        Assert.Equal("localhost", result.DataSource);
        Assert.Equal(SqlServerTestConnectionStringValidator.ApprovedDatabaseName, result.InitialCatalog);
        Assert.True(result.Encrypt);
        Assert.False(result.TrustServerCertificate);
    }

    [Fact]
    public void Validate_AcceptsApprovedLocalDbInstance()
    {
        var connectionString = ValidLocalConnectionString.Replace(
            "Data Source=localhost",
            @"Data Source=(localdb)\MSSQLLocalDB",
            StringComparison.Ordinal);

        var result = SqlServerTestConnectionStringValidator.Validate(connectionString);

        Assert.Equal(@"(localdb)\MSSQLLocalDB", result.DataSource);
    }

    [Fact]
    public void Validate_RejectsTrustServerCertificate()
    {
        var connectionString = ValidLocalConnectionString.Replace(
            "TrustServerCertificate=False",
            "TrustServerCertificate=True",
            StringComparison.Ordinal);

        Assert.Throws<InvalidOperationException>(
            () => SqlServerTestConnectionStringValidator.Validate(connectionString));
    }

    [Fact]
    public void Validate_RejectsExplicitlyDisabledEncryption()
    {
        var connectionString = ValidLocalConnectionString.Replace(
            "Encrypt=True",
            "Encrypt=False",
            StringComparison.Ordinal);

        Assert.Throws<InvalidOperationException>(
            () => SqlServerTestConnectionStringValidator.Validate(connectionString));
    }

    [Fact]
    public void Validate_RejectsRemoteServer()
    {
        var connectionString = ValidLocalConnectionString.Replace(
            "Data Source=localhost",
            "Data Source=sql.example.invalid",
            StringComparison.Ordinal);

        Assert.Throws<InvalidOperationException>(
            () => SqlServerTestConnectionStringValidator.Validate(connectionString));
    }

    [Fact]
    public void Validate_RejectsWrongDatabaseName()
    {
        var connectionString = ValidLocalConnectionString.Replace(
            SqlServerTestConnectionStringValidator.ApprovedDatabaseName,
            "db_helpdesk",
            StringComparison.Ordinal);

        Assert.Throws<InvalidOperationException>(
            () => SqlServerTestConnectionStringValidator.Validate(connectionString));
    }

    [Fact]
    public void Validate_RejectsNonLocalFailoverPartner()
    {
        var connectionString = $"{ValidLocalConnectionString};Failover Partner=sql-failover.example.invalid";

        Assert.Throws<InvalidOperationException>(
            () => SqlServerTestConnectionStringValidator.Validate(connectionString));
    }

    [Fact]
    public void Validate_RejectsAttachedDatabaseFile()
    {
        var connectionString = $"{ValidLocalConnectionString};AttachDbFilename=C:\\temp\\test.mdf";

        Assert.Throws<InvalidOperationException>(
            () => SqlServerTestConnectionStringValidator.Validate(connectionString));
    }

    [Theory]
    [InlineData("Extended Properties")]
    [InlineData("Initial File Name")]
    public void Validate_RejectsAttachedDatabaseFileAliases(string keyword)
    {
        var connectionString = $"{ValidLocalConnectionString};{keyword}=C:\\temp\\test.mdf";

        Assert.Throws<InvalidOperationException>(
            () => SqlServerTestConnectionStringValidator.Validate(connectionString));
    }

    [Fact]
    public void Validate_RejectsUserInstance()
    {
        var connectionString = $"{ValidLocalConnectionString};User Instance=True";

        Assert.Throws<InvalidOperationException>(
            () => SqlServerTestConnectionStringValidator.Validate(connectionString));
    }

    [Fact]
    public void Validate_RejectsImplicitEncryptionAndCertificateSettings()
    {
        const string connectionString =
            $"Data Source=localhost;Initial Catalog={SqlServerTestConnectionStringValidator.ApprovedDatabaseName};Integrated Security=True";

        Assert.Throws<InvalidOperationException>(
            () => SqlServerTestConnectionStringValidator.Validate(connectionString));
    }

    [Fact]
    public void Validate_RejectsConflictingAliasesForDatabaseTarget()
    {
        var connectionString =
            $"{ValidLocalConnectionString};Server=remote.example.invalid";

        Assert.Throws<InvalidOperationException>(
            () => SqlServerTestConnectionStringValidator.Validate(connectionString));
    }
}
