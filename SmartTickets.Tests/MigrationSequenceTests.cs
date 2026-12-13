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
    public void Ef_migrations_assembly_discovers_the_reconciliation_migration_last()
    {
        using var context = CreateMetadataContext();
        var migrations = context.GetService<IMigrationsAssembly>().Migrations;

        Assert.Contains("20250803180000_RemoveCategoriesTable", migrations.Keys);
        Assert.Contains("20260802021041_InitialCreate", migrations.Keys);
        Assert.Contains("20261119202638_RemoveObsoletePredictionFeedbacks", migrations.Keys);
        Assert.Equal("20261129235959_EnsureCategoriesTableRemoved", migrations.Keys.Last());
    }

    [Fact]
    public void Ef_generates_a_script_for_the_reconciliation_without_opening_a_database_connection()
    {
        using var context = CreateMetadataContext();

        var script = context.GetService<IMigrator>().GenerateScript(
            "20261119202638_RemoveObsoletePredictionFeedbacks",
            "20261129235959_EnsureCategoriesTableRemoved");

        Assert.Contains("OBJECT_ID(N'dbo.Categories', N'U')", script);
        Assert.Contains("FK_Tickets_Categories_CategorieId", script);
        Assert.Contains("FK_Interventions_Categories_CategorieId", script);
        Assert.Contains("DROP TABLE [dbo].[Categories]", script);
    }

    [Fact]
    public void Reconciliation_preflights_schema_data_dependencies_and_indexes_before_drop()
    {
        var builder = CreateUpBuilder();
        var sql = Assert.Single(builder.Operations.OfType<SqlOperation>());
        Assert.Contains("OBJECT_ID(N'dbo.Categories', N'U')", sql.Sql);
        Assert.Contains("@CategoriesObjectId IS NOT NULL", sql.Sql);
        Assert.Contains("@CategoriesObjectId IS NULL", sql.Sql);
        Assert.Contains("sys.sql_expression_dependencies", sql.Sql);
        Assert.DoesNotContain("d.referenced_database_name IS NULL", sql.Sql);
        Assert.Contains("sys.synonyms", sql.Sql);
        Assert.Contains("sys.triggers AS t", sql.Sql);
        Assert.Contains("t.parent_class = 0", sql.Sql);
        Assert.Contains("t.is_disabled = 0", sql.Sql);
        Assert.Contains("sys.server_triggers", sql.Sql);
        Assert.Contains("sys.server_trigger_events", sql.Sql);
        Assert.Contains("e.type_desc = N'DROP_TABLE'", sql.Sql);
        Assert.Contains("DDL_TABLE_EVENTS", sql.Sql);
        Assert.Contains("VIEW ANY DEFINITION", sql.Sql);
        Assert.Contains("VIEW DEFINITION", sql.Sql);
        Assert.Contains("sys.sql_modules", sql.Sql);
        Assert.Contains("sm.definition IS NULL", sql.Sql);
        Assert.Contains("SP_EXECUTESQL", sql.Sql);
        Assert.Contains("EXEC @%", sql.Sql);
        Assert.Contains("N'PC'", sql.Sql);
        Assert.Contains("sys.change_tracking_tables", sql.Sql);
        Assert.Contains("sys.database_permissions", sql.Sql);
        Assert.Contains("sys.extended_properties", sql.Sql);
        Assert.Contains("sys.security_predicates", sql.Sql);
        Assert.Contains("sys.all_columns", sql.Sql);
        Assert.Contains("sys.columns AS c", sql.Sql);
        Assert.Contains("sys.fulltext_indexes", sql.Sql);
        Assert.Contains("sys.partitions", sql.Sql);
        Assert.Contains("FK_Tickets_Categories_CategorieId", sql.Sql);
        Assert.Contains("FK_Interventions_Categories_CategorieId", sql.Sql);
        Assert.Contains("IX_Tickets_CategorieId", sql.Sql);
        Assert.Contains("IX_Interventions_CategorieId", sql.Sql);
        Assert.Contains("Infrastructure reseau et systemes (ITANIS: Windows)", sql.Sql);
        Assert.Contains("DROP TABLE [dbo].[Categories]", sql.Sql);
        Assert.DoesNotContain("QUOTENAME(", sql.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DROP INDEX", sql.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("CREATE INDEX", sql.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.False(sql.SuppressTransaction);
        Assert.Empty(builder.Operations.OfType<DropTableOperation>());
        Assert.Empty(builder.Operations.OfType<DropIndexOperation>());
    }

    [Fact]
    public void Reconciliation_checks_orphans_in_both_tables_when_both_foreign_keys_are_absent()
    {
        var sql = CreateUpOperation().Sql;
        var noForeignKeys = sql.IndexOf(
            "IF @CategoriesForeignKeyCount = 0",
            StringComparison.Ordinal);
        Assert.True(noForeignKeys >= 0);

        var ticketsCheck = sql.IndexOf("FROM dbo.Tickets AS t", noForeignKeys, StringComparison.Ordinal);
        Assert.True(ticketsCheck > noForeignKeys);
        var ticketCategoryMatch = sql.IndexOf("c.Id = t.CategorieId", ticketsCheck, StringComparison.Ordinal);
        Assert.True(ticketCategoryMatch > ticketsCheck);
        var interventionsCheck = sql.IndexOf(
            "FROM dbo.Interventions AS i",
            ticketsCheck,
            StringComparison.Ordinal);
        Assert.True(interventionsCheck > ticketCategoryMatch);
        var interventionCategoryMatch = sql.IndexOf(
            "c.Id = i.CategorieId",
            interventionsCheck,
            StringComparison.Ordinal);
        Assert.True(interventionCategoryMatch > interventionsCheck);
        var refusal = sql.IndexOf("THROW 51023", interventionCategoryMatch, StringComparison.Ordinal);
        Assert.True(refusal > interventionCategoryMatch);
        var foreignKeyDrop = sql.IndexOf(
            "ALTER TABLE [dbo].[Tickets] DROP CONSTRAINT",
            refusal,
            StringComparison.Ordinal);
        Assert.True(foreignKeyDrop > refusal);
        var tableDrop = sql.IndexOf("DROP TABLE [dbo].[Categories]", foreignKeyDrop, StringComparison.Ordinal);

        Assert.True(tableDrop > foreignKeyDrop);
        Assert.Contains("OR EXISTS (", sql.Substring(noForeignKeys, refusal - noForeignKeys));
        Assert.Contains("WHERE NOT EXISTS (", sql.Substring(noForeignKeys, refusal - noForeignKeys));
    }

    [Fact]
    public void Reconciliation_accepts_only_zero_or_two_expected_active_trusted_foreign_keys()
    {
        var sql = CreateUpOperation().Sql;
        var countGuard = sql.IndexOf(
            "@CategoriesForeignKeyCount NOT IN (0, 2)",
            StringComparison.Ordinal);
        Assert.True(countGuard >= 0);

        var countRefusal = sql.IndexOf("THROW 51010", countGuard, StringComparison.Ordinal);
        Assert.True(countRefusal > countGuard);
        var disabledGuard = sql.IndexOf("fk.is_disabled = 1", countRefusal, StringComparison.Ordinal);
        Assert.True(disabledGuard > countRefusal);
        var untrustedGuard = sql.IndexOf("fk.is_not_trusted = 1", disabledGuard, StringComparison.Ordinal);
        Assert.True(untrustedGuard > disabledGuard);
        var stateRefusal = sql.IndexOf("THROW 51011", untrustedGuard, StringComparison.Ordinal);
        Assert.True(stateRefusal > untrustedGuard);
        var expectedTicketsFk = sql.IndexOf(
            "FK_Tickets_Categories_CategorieId",
            stateRefusal,
            StringComparison.Ordinal);
        Assert.True(expectedTicketsFk > stateRefusal);
        var expectedInterventionsFk = sql.IndexOf(
            "FK_Interventions_Categories_CategorieId",
            expectedTicketsFk,
            StringComparison.Ordinal);
        Assert.True(expectedInterventionsFk > expectedTicketsFk);
        var completeSetRefusal = sql.IndexOf("THROW 51012", expectedInterventionsFk, StringComparison.Ordinal);
        Assert.True(completeSetRefusal > expectedInterventionsFk);
        var tableDrop = sql.IndexOf("DROP TABLE [dbo].[Categories]", completeSetRefusal, StringComparison.Ordinal);

        Assert.True(tableDrop > completeSetRefusal);
    }

    [Fact]
    public void Reconciliation_down_refuses_to_fabricate_deleted_category_data_or_indexes()
    {
        var migration = new EnsureCategoriesTableRemoved();
        var builder = new MigrationBuilder("Microsoft.EntityFrameworkCore.SqlServer");

        var down = typeof(Migration)
            .GetMethod("Down", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(down);
        var invocation = Assert.Throws<TargetInvocationException>(
            () => down!.Invoke(migration, new object[] { builder }));

        Assert.IsType<InvalidOperationException>(invocation.InnerException);
        Assert.Contains("verified database backup", invocation.InnerException!.Message);
        Assert.Empty(builder.Operations);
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

    private static MigrationBuilder CreateUpBuilder()
    {
        var migration = new EnsureCategoriesTableRemoved();
        var builder = new MigrationBuilder("Microsoft.EntityFrameworkCore.SqlServer");
        var up = typeof(Migration)
            .GetMethod("Up", BindingFlags.Instance | BindingFlags.NonPublic);

        Assert.NotNull(up);
        up!.Invoke(migration, new object[] { builder });

        return builder;
    }

    private static SqlOperation CreateUpOperation()
    {
        return Assert.Single(CreateUpBuilder().Operations.OfType<SqlOperation>());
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
