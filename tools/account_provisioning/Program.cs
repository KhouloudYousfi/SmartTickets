using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.Services;

if (Console.IsInputRedirected)
{
    Console.Error.WriteLine("Account provisioning requires an interactive console.");
    return 1;
}

if (args.Length != 1
    || args[0] is not ("provision" or "list-pending" or "approve-pending" or "reset-password"))
{
    Console.Error.WriteLine(
        "Usage: dotnet run --project tools\\account_provisioning\\SmartTickets.AccountProvisioning.csproj -- <provision|list-pending|approve-pending|reset-password>");
    return 2;
}

var configuration = new ConfigurationBuilder()
    .AddEnvironmentVariables()
    .Build();
var connectionString = configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
{
    Console.Error.WriteLine(
        "Set ConnectionStrings__DefaultConnection in the trusted local environment before running this tool.");
    return 2;
}

SqlConnectionStringBuilder connectionDetails;
try
{
    connectionDetails = new SqlConnectionStringBuilder(connectionString);
}
catch (ArgumentException)
{
    Console.Error.WriteLine("The configured database connection string is invalid.");
    return 2;
}

if (string.IsNullOrWhiteSpace(connectionDetails.DataSource)
    || string.IsNullOrWhiteSpace(connectionDetails.InitialCatalog))
{
    Console.Error.WriteLine("The configured database connection must specify an explicit server and database.");
    return 2;
}

Console.WriteLine(
    $"Database target: server '{connectionDetails.DataSource}', database '{connectionDetails.InitialCatalog}'.");
if (!Confirm("Continue with this exact database target? Type YES to continue: "))
{
    Console.WriteLine("Operation cancelled.");
    return 3;
}

var options = new DbContextOptionsBuilder<AppDbContext>()
    .UseSqlServer(connectionString)
    .Options;

try
{
    await using var dbContext = new AppDbContext(options);
    var provisioner = new AccountProvisioningService(dbContext, configuration);

    switch (args[0])
    {
        case "provision":
            await ProvisionNewAccountAsync(provisioner);
            break;
        case "list-pending":
            await ListPendingAccountsAsync(provisioner);
            break;
        case "approve-pending":
            await ApprovePendingAccountAsync(provisioner);
            break;
        case "reset-password":
            await ResetPasswordAsync(provisioner);
            break;
    }

    return 0;
}
catch (InvalidOperationException exception)
{
    Console.Error.WriteLine(exception.Message);
    return 1;
}
catch (DbUpdateException)
{
    Console.Error.WriteLine("The account change could not be saved. Check the trusted database configuration and account state.");
    return 1;
}
catch (DbException)
{
    Console.Error.WriteLine("The database operation failed. Verify the confirmed target and local connectivity.");
    return 1;
}

static async Task ProvisionNewAccountAsync(AccountProvisioningService provisioner)
{
    var email = ReadRequiredLine("Email: ");
    var nom = ReadRequiredLine("Nom: ");
    var prenom = ReadRequiredLine("Prénom: ");
    var personIsAuthorized = Confirm(
        "Confirm that this person is explicitly authorized to use SmartTickets (type YES): ");
    var emailWasVerified = Confirm(
        "Confirm that you verified this email through a trusted channel (type YES): ");
    var password = ReadPassword("Mot de passe: ");
    var confirmation = ReadPassword("Confirmer le mot de passe: ");

    await provisioner.ProvisionAsync(
        email,
        nom,
        prenom,
        password,
        confirmation,
        personIsAuthorized,
        emailWasVerified);
    Console.WriteLine("Authorized local account provisioned.");
}

static async Task ListPendingAccountsAsync(AccountProvisioningService provisioner)
{
    var pending = await provisioner.ListPendingAsync();
    if (pending.Count == 0)
    {
        Console.WriteLine("No pending local accounts.");
        return;
    }

    foreach (var account in pending)
    {
        Console.WriteLine(
            $"{account.Email} | {account.Nom}, {account.Prenom} | active={account.IsActive} | created={account.CreatedAt:O}");
    }
}

static async Task ApprovePendingAccountAsync(AccountProvisioningService provisioner)
{
    await ListPendingAccountsAsync(provisioner);
    var email = ReadRequiredLine("Email to approve: ");
    var personIsAuthorized = Confirm(
        "Confirm this person's identity and authorization to use SmartTickets (type YES): ");
    var emailWasVerified = Confirm(
        "Confirm that you verified this email through a trusted channel (type YES): ");
    var password = ReadPassword("Set a new password; do not reuse the submitted password: ");
    var confirmation = ReadPassword("Confirm the new password: ");

    await provisioner.ApprovePendingAsync(
        email,
        password,
        confirmation,
        personIsAuthorized,
        emailWasVerified);
    Console.WriteLine("Pending account approved with a new BCrypt password.");
}

static async Task ResetPasswordAsync(AccountProvisioningService provisioner)
{
    var email = ReadRequiredLine("Email: ");
    var personIsAuthorized = Confirm(
        "Confirm that this person is explicitly authorized to use SmartTickets (type YES): ");
    var emailWasVerified = Confirm(
        "Confirm that you verified this email through a trusted channel (type YES): ");
    var password = ReadPassword("New password: ");
    var confirmation = ReadPassword("Confirm the new password: ");

    await provisioner.ResetPasswordAsync(
        email,
        password,
        confirmation,
        personIsAuthorized,
        emailWasVerified);
    Console.WriteLine("Password reset to a new BCrypt credential.");
}

static string ReadRequiredLine(string prompt)
{
    Console.Write(prompt);
    var value = Console.ReadLine()?.Trim();
    if (string.IsNullOrWhiteSpace(value))
    {
        throw new InvalidOperationException("A required value was not provided.");
    }

    return value;
}

static bool Confirm(string prompt)
{
    Console.Write(prompt);
    var answer = Console.ReadLine();
    return string.Equals(answer?.Trim(), "YES", StringComparison.OrdinalIgnoreCase);
}

static string ReadPassword(string prompt)
{
    Console.Write(prompt);
    var password = new System.Text.StringBuilder();
    while (true)
    {
        var key = Console.ReadKey(intercept: true);
        if (key.Key == ConsoleKey.Enter)
        {
            Console.WriteLine();
            return password.ToString();
        }

        if (key.Key == ConsoleKey.Backspace)
        {
            if (password.Length > 0)
            {
                password.Length--;
            }

            continue;
        }

        if (!char.IsControl(key.KeyChar))
        {
            password.Append(key.KeyChar);
        }
    }
}
