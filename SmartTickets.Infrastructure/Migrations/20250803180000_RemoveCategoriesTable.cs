using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartTickets.Infrastructure.Migrations;

/// <summary>
/// Migration manuelle : suppression définitive de la table Categories et de ses contraintes FK.
/// Cette table est obsolète et remplacée par l'enum TicketCategory.
/// Les champs CategorieId dans Interventions et Tickets deviennent de simples int (sans FK).
/// </summary>
public partial class RemoveCategoriesTable : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Étape 1 : Supprimer dynamiquement toutes les FK référençant Categories
        migrationBuilder.Sql(@"
            DECLARE @sql NVARCHAR(MAX) = '';
            SELECT @sql = @sql + 'ALTER TABLE [' + OBJECT_NAME(parent_object_id) + '] DROP CONSTRAINT [' + name + '];' + CHAR(13)
            FROM sys.foreign_keys
            WHERE referenced_object_id = OBJECT_ID('Categories');
            IF LEN(@sql) > 0 EXEC sp_executesql @sql;");

        // Étape 2 : Supprimer la table Categories
        migrationBuilder.Sql("IF OBJECT_ID('dbo.Categories', 'U') IS NOT NULL DROP TABLE [Categories];");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Recréer la table Categories (pour rollback uniquement)
        migrationBuilder.CreateTable(
            name: "Categories",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Nom = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Categories", x => x.Id);
            });

        // Recréer les données de seed
        migrationBuilder.InsertData(
            table: "Categories",
            columns: new[] { "Id", "Nom", "Description" },
            values: new object[,]
            {
                { 1, "HelpDesk / Support", "Support technique et assistance utilisateur" },
                { 2, "Developpement", "Developpement et maintenance applicative" },
                { 3, "Infrastructure", "Infrastructure reseau et systemes (ITANIS: Windows)" }
            });

        // Recréer les FK (si les colonnes existent encore)
        migrationBuilder.Sql(@"
            IF COL_LENGTH('dbo.Interventions', 'CategorieId') IS NOT NULL
                ALTER TABLE [Interventions] ADD CONSTRAINT [FK_Interventions_Categories_CategorieId]
                FOREIGN KEY ([CategorieId]) REFERENCES [Categories] ([Id]) ON DELETE RESTRICT;

            IF COL_LENGTH('dbo.Tickets', 'CategorieId') IS NOT NULL
                ALTER TABLE [Tickets] ADD CONSTRAINT [FK_Tickets_Categories_CategorieId]
                FOREIGN KEY ([CategorieId]) REFERENCES [Categories] ([Id]) ON DELETE RESTRICT;");
    }
}