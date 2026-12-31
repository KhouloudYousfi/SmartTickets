using System.Reflection;
using SmartTickets.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.Migrations;

namespace SmartTickets.Tests;

public sealed class MigrationSequenceTests
{
    private static readonly string[] InitialCleanSchemaTables =
    [
        "Agents",
        "AppUsers",
        "Companies",
        "Contacts",
        "Interventions",
        "RefreshTokens",
        "Tickets",
        "TicketCollaborateurs"
    ];

    [Fact]
    public void Current_model_has_no_categories_or_prediction_feedback_entities()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer("Server=(local);Database=MigrationSequenceMetadata;Trusted_Connection=True")
            .Options;
        using var context = new AppDbContext(options);

        Assert.DoesNotContain(context.Model.GetEntityTypes(),
            entity => entity.ClrType.Name is "Category" or "PredictionFeedback");
        Assert.Null(context.Model.FindEntityType("SmartTickets.Core.Entities.Category"));
        Assert.Null(context.Model.FindEntityType("SmartTickets.Core.Entities.PredictionFeedback"));
        AssertCategoryIdIsInteger(context.Model, typeof(Ticket), nameof(Ticket.CategorieId));
        AssertCategoryIdIsInteger(context.Model, typeof(Intervention), nameof(Intervention.CategorieId));
        Assert.Equal("int", context.Model.FindEntityType(typeof(Ticket))!
            .FindProperty(nameof(Ticket.CategorieId))!.GetColumnType());
        Assert.Equal("int", context.Model.FindEntityType(typeof(Intervention))!
            .FindProperty(nameof(Intervention.CategorieId))!.GetColumnType());
        AssertNoCategoryForeignKeys(context.Model);
    }

    [Fact]
    public void Ef_migrations_assembly_discovers_the_initial_clean_schema()
    {
        using var context = CreateMetadataContext();
        var migrations = context.GetService<IMigrationsAssembly>().Migrations;

        var migrationId = Assert.Single(migrations.Keys);
        Assert.Equal("20261221194130_InitialCleanSchema", migrationId);
        Assert.Equal(typeof(InitialCleanSchema), migrations[migrationId]);
    }

    [Fact]
    public void Ef_generates_a_script_for_the_initial_clean_schema_without_opening_a_database_connection()
    {
        using var context = CreateMetadataContext();

        var script = context.GetService<IMigrator>().GenerateScript(
            fromMigration: null,
            toMigration: "20261221194130_InitialCleanSchema");

        Assert.Contains("CREATE TABLE", script, StringComparison.OrdinalIgnoreCase);
        foreach (var table in InitialCleanSchemaTables)
        {
            Assert.Contains($"[{table}]", script);
        }
        Assert.DoesNotContain("CREATE TABLE [Categories]", script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PredictionFeedback", script, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Initial_clean_schema_creates_expected_tables_and_integer_category_ids_without_category_foreign_keys()
    {
        var createdTables = CreateMigrationBuilder("Up")
            .Operations
            .OfType<CreateTableOperation>()
            .ToArray();

        Assert.Equal(
            InitialCleanSchemaTables.OrderBy(name => name, StringComparer.Ordinal),
            createdTables.Select(table => table.Name).OrderBy(name => name, StringComparer.Ordinal));
        Assert.DoesNotContain(createdTables.SelectMany(table => table.ForeignKeys),
            foreignKey => foreignKey.PrincipalTable == "Categories");

        foreach (var tableName in new[] { "Tickets", "Interventions" })
        {
            var table = Assert.Single(createdTables, candidate => candidate.Name == tableName);
            var categoryId = Assert.Single(table.Columns, column => column.Name == "CategorieId");
            Assert.Equal(typeof(int), categoryId.ClrType);
            Assert.Equal("int", categoryId.ColumnType);
        }
    }

    [Fact]
    public void Initial_clean_schema_down_drops_only_tables_it_creates()
    {
        var droppedTables = CreateMigrationBuilder("Down")
            .Operations
            .OfType<DropTableOperation>()
            .Select(table => table.Name)
            .OrderBy(name => name, StringComparer.Ordinal);

        Assert.Equal(
            InitialCleanSchemaTables.OrderBy(name => name, StringComparer.Ordinal),
            droppedTables);
    }

    [Fact]
    public void Snapshot_has_no_category_or_prediction_feedback_entities()
    {
        var snapshot = new AppDbContextModelSnapshot();
        var builder = new ModelBuilder();

        var buildModel = typeof(ModelSnapshot)
            .GetMethod("BuildModel", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(buildModel);
        buildModel!.Invoke(snapshot, new object[] { builder });

        var snapshotModel = builder.FinalizeModel();
        Assert.DoesNotContain(snapshotModel.GetEntityTypes(),
            entity => entity.Name.Contains("Category", StringComparison.OrdinalIgnoreCase)
                   || entity.Name.Contains("PredictionFeedback", StringComparison.OrdinalIgnoreCase));
        AssertCategoryIdIsInteger(snapshotModel, "SmartTickets.Core.Entities.Ticket", "CategorieId");
        AssertCategoryIdIsInteger(snapshotModel, "SmartTickets.Core.Entities.Intervention", "CategorieId");
        AssertNoCategoryForeignKeys(snapshotModel);
    }

    private static AppDbContext CreateMetadataContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer("Server=(local);Database=MigrationSequenceMetadata;Trusted_Connection=True")
            .Options;
        return new AppDbContext(options);
    }

    private static MigrationBuilder CreateMigrationBuilder(string methodName)
    {
        var migration = new InitialCleanSchema();
        var builder = new MigrationBuilder("Microsoft.EntityFrameworkCore.SqlServer");
        var method = typeof(InitialCleanSchema)
            .GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);

        Assert.NotNull(method);
        method!.Invoke(migration, new object[] { builder });

        return builder;
    }

    private static void AssertCategoryIdIsInteger(
        Microsoft.EntityFrameworkCore.Metadata.IModel model,
        Type entityType,
        string propertyName)
    {
        var entity = Assert.IsAssignableFrom<Microsoft.EntityFrameworkCore.Metadata.IEntityType>(
            model.FindEntityType(entityType));
        var property = Assert.IsAssignableFrom<Microsoft.EntityFrameworkCore.Metadata.IProperty>(
            entity.FindProperty(propertyName));
        Assert.Equal(typeof(int), property.ClrType);
    }

    private static void AssertCategoryIdIsInteger(
        Microsoft.EntityFrameworkCore.Metadata.IModel model,
        string entityName,
        string propertyName)
    {
        var entity = Assert.IsAssignableFrom<Microsoft.EntityFrameworkCore.Metadata.IEntityType>(
            model.FindEntityType(entityName));
        var property = Assert.IsAssignableFrom<Microsoft.EntityFrameworkCore.Metadata.IProperty>(
            entity.FindProperty(propertyName));
        Assert.Equal(typeof(int), property.ClrType);
    }

    private static void AssertNoCategoryForeignKeys(
        Microsoft.EntityFrameworkCore.Metadata.IModel model)
    {
        Assert.DoesNotContain(
            model.GetEntityTypes().SelectMany(entity => entity.GetForeignKeys()),
            foreignKey => string.Equals(
                foreignKey.PrincipalEntityType.GetTableName(),
                "Categories",
                StringComparison.OrdinalIgnoreCase));
    }
}
