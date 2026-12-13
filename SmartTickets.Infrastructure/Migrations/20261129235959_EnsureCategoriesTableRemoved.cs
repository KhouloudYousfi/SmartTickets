using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SmartTickets.Infrastructure.Data;

#nullable disable

namespace SmartTickets.Infrastructure.Migrations;

/// <summary>
/// Réconcilie les anciens historiques EF avec le modèle actuel, qui utilise TicketCategory
/// sous forme d'identifiant entier et ne contient plus de table Categories.
/// </summary>
[DbContext(typeof(AppDbContext))]
[Migration("20261129235959_EnsureCategoriesTableRemoved")]
public partial class EnsureCategoriesTableRemoved : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
            IF COALESCE(HAS_PERMS_BY_NAME(DB_NAME(), N'DATABASE', N'VIEW DEFINITION'), 0) <> 1
            BEGIN
                THROW 51014, N'Categories reconciliation stopped: database-wide metadata visibility is required.', 1;
            END;

            DECLARE @CategoriesObjectId int = OBJECT_ID(N'dbo.Categories', N'U');
            DECLARE @TicketsObjectId int = OBJECT_ID(N'dbo.Tickets', N'U');
            DECLARE @InterventionsObjectId int = OBJECT_ID(N'dbo.Interventions', N'U');

            IF @TicketsObjectId IS NULL OR @InterventionsObjectId IS NULL
            BEGIN
                THROW 51000, N'Categories reconciliation stopped: dbo.Tickets or dbo.Interventions is missing.', 1;
            END;

            IF OBJECT_ID(N'dbo.Categories') IS NOT NULL AND @CategoriesObjectId IS NULL
            BEGIN
                THROW 51001, N'Categories reconciliation stopped: dbo.Categories exists but is not a user table.', 1;
            END;

            IF EXISTS (
                SELECT 1
                FROM sys.tables AS t
                INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id
                WHERE t.name = N'Categories'
                    AND (s.name <> N'dbo' OR t.object_id <> COALESCE(@CategoriesObjectId, -1))
            )
            BEGIN
                THROW 51002, N'Categories reconciliation stopped: another schema contains a Categories table.', 1;
            END;

            IF EXISTS (
                SELECT 1
                FROM sys.synonyms AS s
                WHERE PARSENAME(REPLACE(REPLACE(s.base_object_name, N'[', N''), N']', N''), 1) = N'Categories'
                    AND (
                        PARSENAME(REPLACE(REPLACE(s.base_object_name, N'[', N''), N']', N''), 2) IS NULL
                        OR PARSENAME(REPLACE(REPLACE(s.base_object_name, N'[', N''), N']', N''), 2) = N'dbo'
                    )
            )
            BEGIN
                THROW 51003, N'Categories reconciliation stopped: a synonym references dbo.Categories.', 1;
            END;

            IF NOT EXISTS (
                SELECT 1
                FROM sys.columns
                WHERE object_id = @TicketsObjectId
                    AND name = N'CategorieId'
                    AND system_type_id = 56
                    AND user_type_id = 56
                    AND is_nullable = 0
            )
                OR NOT EXISTS (
                    SELECT 1
                    FROM sys.columns
                    WHERE object_id = @InterventionsObjectId
                        AND name = N'CategorieId'
                        AND system_type_id = 56
                        AND user_type_id = 56
                        AND is_nullable = 0
                )
            BEGIN
                THROW 51004, N'Categories reconciliation stopped: expected non-null int CategorieId columns were not found.', 1;
            END;

            IF NOT EXISTS (
                SELECT 1
                FROM sys.indexes AS i
                WHERE i.object_id = @TicketsObjectId
                    AND i.name = N'IX_Tickets_CategorieId'
                    AND i.type = 2
                    AND i.is_unique = 0
                    AND i.is_disabled = 0
                    AND i.is_hypothetical = 0
                    AND i.has_filter = 0
                    AND (
                        SELECT COUNT(*)
                        FROM sys.index_columns AS ic
                        WHERE ic.object_id = i.object_id
                            AND ic.index_id = i.index_id
                    ) = 1
                    AND EXISTS (
                        SELECT 1
                        FROM sys.index_columns AS ic
                        INNER JOIN sys.columns AS c
                            ON c.object_id = ic.object_id
                            AND c.column_id = ic.column_id
                        WHERE ic.object_id = i.object_id
                            AND ic.index_id = i.index_id
                            AND c.name = N'CategorieId'
                            AND ic.key_ordinal = 1
                            AND ic.is_included_column = 0
                    )
            )
                OR NOT EXISTS (
                    SELECT 1
                    FROM sys.indexes AS i
                    WHERE i.object_id = @InterventionsObjectId
                        AND i.name = N'IX_Interventions_CategorieId'
                        AND i.type = 2
                        AND i.is_unique = 0
                        AND i.is_disabled = 0
                        AND i.is_hypothetical = 0
                        AND i.has_filter = 0
                        AND (
                            SELECT COUNT(*)
                            FROM sys.index_columns AS ic
                            WHERE ic.object_id = i.object_id
                                AND ic.index_id = i.index_id
                        ) = 1
                        AND EXISTS (
                            SELECT 1
                            FROM sys.index_columns AS ic
                            INNER JOIN sys.columns AS c
                                ON c.object_id = ic.object_id
                                AND c.column_id = ic.column_id
                            WHERE ic.object_id = i.object_id
                                AND ic.index_id = i.index_id
                                AND c.name = N'CategorieId'
                                AND ic.key_ordinal = 1
                                AND ic.is_included_column = 0
                        )
                )
            BEGIN
                THROW 51005, N'Categories reconciliation stopped: a required CategorieId index is missing or has an unexpected definition.', 1;
            END;

            IF EXISTS (
                SELECT 1
                FROM sys.sql_expression_dependencies AS d
                INNER JOIN sys.objects AS o ON o.object_id = d.referencing_id
                WHERE (
                    d.referenced_id = @CategoriesObjectId
                    OR (
                        d.referenced_id IS NULL
                        AND d.referenced_entity_name = N'Categories'
                        AND (d.referenced_schema_name IS NULL OR d.referenced_schema_name = N'dbo')
                    )
                )
                    AND o.type IN (N'V', N'P', N'FN', N'IF', N'TF', N'TR')
            )
            BEGIN
                THROW 51006, N'Categories reconciliation stopped: a SQL module depends on or references Categories.', 1;
            END;

            IF @CategoriesObjectId IS NOT NULL
            BEGIN
                IF EXISTS (
                    SELECT 1
                    FROM sys.sql_modules AS sm
                    INNER JOIN sys.objects AS o ON o.object_id = sm.object_id
                    WHERE (
                        o.type IN (N'V', N'P', N'FN', N'IF', N'TF', N'TR')
                        AND (
                            sm.definition IS NULL
                            OR LOWER(sm.definition) LIKE N'%categories%'
                            OR UPPER(sm.definition) LIKE N'%SP_EXECUTESQL%'
                            OR UPPER(sm.definition) LIKE N'%EXEC(%'
                            OR UPPER(sm.definition) LIKE N'%EXEC (%'
                            OR UPPER(sm.definition) LIKE N'%EXECUTE(%'
                            OR UPPER(sm.definition) LIKE N'%EXECUTE (%'
                            OR UPPER(sm.definition) LIKE N'%EXEC @%'
                        )
                    )
                    OR EXISTS (
                        SELECT 1
                        FROM sys.objects
                        WHERE type IN (N'PC', N'FS', N'FT', N'TA')
                    )
                )
                BEGIN
                    THROW 51018, N'Categories reconciliation stopped: an opaque, dynamic, or Categories-related database module prevents dependency verification.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM sys.triggers AS t
                    WHERE t.parent_class = 0
                        AND t.is_disabled = 0
                )
                BEGIN
                    THROW 51007, N'Categories reconciliation stopped: an enabled database DDL trigger may react to dropping a table.', 1;
                END;

                DECLARE @EngineEdition int = CONVERT(int, SERVERPROPERTY(N'EngineEdition'));

                IF @EngineEdition IS NULL
                BEGIN
                    THROW 51015, N'Categories reconciliation stopped: the SQL Server engine edition could not be established.', 1;
                END;

                IF @EngineEdition <> 5
                BEGIN
                    IF COALESCE(HAS_PERMS_BY_NAME(NULL, N'SERVER', N'VIEW ANY DEFINITION'), 0) <> 1
                    BEGIN
                        THROW 51016, N'Categories reconciliation stopped: server-wide metadata visibility is required to inspect server DDL triggers.', 1;
                    END;

                    IF EXISTS (
                        SELECT 1
                        FROM sys.server_triggers AS t
                        INNER JOIN sys.server_trigger_events AS e ON e.object_id = t.object_id
                        WHERE t.is_disabled = 0
                            AND (
                                e.type_desc = N'DROP_TABLE'
                                OR e.event_group_type_desc IN (N'DDL_TABLE_EVENTS', N'DDL_DATABASE_LEVEL_EVENTS')
                            )
                    )
                    BEGIN
                        THROW 51017, N'Categories reconciliation stopped: an enabled server DDL trigger subscribes to DROP_TABLE.', 1;
                    END;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM sys.tables AS t
                    WHERE t.object_id = @CategoriesObjectId
                        AND (
                            t.is_tracked_by_cdc = 1
                            OR t.is_replicated = 1
                            OR t.is_merge_published = 1
                            OR t.is_sync_tran_subscribed = 1
                        )
                )
                    OR EXISTS (
                        SELECT 1
                        FROM sys.change_tracking_tables
                        WHERE object_id = @CategoriesObjectId
                    )
                    OR EXISTS (
                        SELECT 1
                        FROM sys.database_permissions
                        WHERE class = 1
                            AND major_id = @CategoriesObjectId
                    )
                    OR EXISTS (
                        SELECT 1
                        FROM sys.extended_properties
                        WHERE major_id = @CategoriesObjectId
                    )
                    OR EXISTS (
                        SELECT 1
                        FROM sys.fulltext_indexes
                        WHERE object_id = @CategoriesObjectId
                    )
                    OR EXISTS (
                        SELECT 1
                        FROM sys.stats
                        WHERE object_id = @CategoriesObjectId
                            AND user_created = 1
                    )
                    OR EXISTS (
                        SELECT 1
                        FROM sys.partitions
                        WHERE object_id = @CategoriesObjectId
                            AND data_compression <> 0
                    )
                    OR EXISTS (
                        SELECT 1
                        FROM sys.indexes AS i
                        INNER JOIN sys.data_spaces AS ds ON ds.data_space_id = i.data_space_id
                        WHERE i.object_id = @CategoriesObjectId
                            AND ds.type = N'PS'
                    )
                BEGIN
                    THROW 51019, N'Categories reconciliation stopped: the table has replication, tracking, security, metadata, full-text, statistics, compression, or partitioning state.', 1;
                END;

                IF OBJECT_ID(N'sys.security_predicates') IS NOT NULL
                BEGIN
                    EXEC sys.sp_executesql N'
                        IF EXISTS (
                            SELECT 1
                            FROM sys.security_predicates
                            WHERE target_object_id = @ObjectId
                        )
                        BEGIN
                            THROW 51020, N''Categories reconciliation stopped: a row-level security predicate targets dbo.Categories.'', 1;
                        END;',
                        N'@ObjectId int',
                        @ObjectId = @CategoriesObjectId;
                END;

                DECLARE @CategoriesTableFeaturePredicate nvarchar(max) = N'';

                IF EXISTS (
                    SELECT 1
                    FROM sys.all_columns
                    WHERE object_id = OBJECT_ID(N'sys.tables')
                        AND name = N'is_memory_optimized'
                )
                    SET @CategoriesTableFeaturePredicate += N' OR t.is_memory_optimized = 1';

                IF EXISTS (
                    SELECT 1
                    FROM sys.all_columns
                    WHERE object_id = OBJECT_ID(N'sys.tables')
                        AND name = N'is_filetable'
                )
                    SET @CategoriesTableFeaturePredicate += N' OR t.is_filetable = 1';

                IF EXISTS (
                    SELECT 1
                    FROM sys.all_columns
                    WHERE object_id = OBJECT_ID(N'sys.tables')
                        AND name = N'temporal_type'
                )
                    SET @CategoriesTableFeaturePredicate += N' OR t.temporal_type <> 0';

                IF EXISTS (
                    SELECT 1
                    FROM sys.all_columns
                    WHERE object_id = OBJECT_ID(N'sys.tables')
                        AND name = N'is_remote_data_archive_enabled'
                )
                    SET @CategoriesTableFeaturePredicate += N' OR t.is_remote_data_archive_enabled = 1';

                IF EXISTS (
                    SELECT 1
                    FROM sys.all_columns
                    WHERE object_id = OBJECT_ID(N'sys.tables')
                        AND name = N'is_external'
                )
                    SET @CategoriesTableFeaturePredicate += N' OR t.is_external = 1';

                IF EXISTS (
                    SELECT 1
                    FROM sys.all_columns
                    WHERE object_id = OBJECT_ID(N'sys.tables')
                        AND name = N'is_node'
                )
                    SET @CategoriesTableFeaturePredicate += N' OR t.is_node = 1';

                IF EXISTS (
                    SELECT 1
                    FROM sys.all_columns
                    WHERE object_id = OBJECT_ID(N'sys.tables')
                        AND name = N'is_edge'
                )
                    SET @CategoriesTableFeaturePredicate += N' OR t.is_edge = 1';

                IF EXISTS (
                    SELECT 1
                    FROM sys.all_columns
                    WHERE object_id = OBJECT_ID(N'sys.tables')
                        AND name = N'filestream_data_space_id'
                )
                    SET @CategoriesTableFeaturePredicate += N' OR t.filestream_data_space_id <> 0';

                IF EXISTS (
                    SELECT 1
                    FROM sys.all_columns
                    WHERE object_id = OBJECT_ID(N'sys.tables')
                        AND name = N'lob_data_space_id'
                )
                    SET @CategoriesTableFeaturePredicate += N' OR t.lob_data_space_id <> 0';

                IF EXISTS (
                    SELECT 1
                    FROM sys.all_columns
                    WHERE object_id = OBJECT_ID(N'sys.tables')
                        AND name = N'lock_escalation'
                )
                    SET @CategoriesTableFeaturePredicate += N' OR t.lock_escalation <> 0';

                IF EXISTS (
                    SELECT 1
                    FROM sys.all_columns
                    WHERE object_id = OBJECT_ID(N'sys.tables')
                        AND name = N'history_table_id'
                )
                    SET @CategoriesTableFeaturePredicate += N' OR t.history_table_id IS NOT NULL';

                IF EXISTS (
                    SELECT 1
                    FROM sys.all_columns
                    WHERE object_id = OBJECT_ID(N'sys.tables')
                        AND name = N'ledger_type'
                )
                    SET @CategoriesTableFeaturePredicate += N' OR t.ledger_type <> 0';

                IF @CategoriesTableFeaturePredicate <> N''
                BEGIN
                    DECLARE @CategoriesTableFeatureSql nvarchar(max) =
                        N'IF EXISTS (
                            SELECT 1
                            FROM sys.tables AS t
                            WHERE t.object_id = @ObjectId
                                AND (' + STUFF(@CategoriesTableFeaturePredicate, 1, 4, N'') + N')
                        )
                        BEGIN
                            THROW 51021, N''Categories reconciliation stopped: dbo.Categories uses an unsupported SQL Server table feature.'', 1;
                        END;';

                    EXEC sys.sp_executesql
                        @CategoriesTableFeatureSql,
                        N'@ObjectId int',
                        @ObjectId = @CategoriesObjectId;
                END;

                DECLARE @CategoriesColumnFeaturePredicate nvarchar(max) = N'';

                IF EXISTS (
                    SELECT 1
                    FROM sys.all_columns
                    WHERE object_id = OBJECT_ID(N'sys.columns')
                        AND name = N'is_sparse'
                )
                    SET @CategoriesColumnFeaturePredicate += N' OR c.is_sparse = 1';

                IF EXISTS (
                    SELECT 1
                    FROM sys.all_columns
                    WHERE object_id = OBJECT_ID(N'sys.columns')
                        AND name = N'is_column_set'
                )
                    SET @CategoriesColumnFeaturePredicate += N' OR c.is_column_set = 1';

                IF EXISTS (
                    SELECT 1
                    FROM sys.all_columns
                    WHERE object_id = OBJECT_ID(N'sys.columns')
                        AND name = N'is_filestream'
                )
                    SET @CategoriesColumnFeaturePredicate += N' OR c.is_filestream = 1';

                IF EXISTS (
                    SELECT 1
                    FROM sys.all_columns
                    WHERE object_id = OBJECT_ID(N'sys.columns')
                        AND name = N'is_hidden'
                )
                    SET @CategoriesColumnFeaturePredicate += N' OR c.is_hidden = 1';

                IF EXISTS (
                    SELECT 1
                    FROM sys.all_columns
                    WHERE object_id = OBJECT_ID(N'sys.columns')
                        AND name = N'is_rowguidcol'
                )
                    SET @CategoriesColumnFeaturePredicate += N' OR c.is_rowguidcol = 1';

                IF EXISTS (
                    SELECT 1
                    FROM sys.all_columns
                    WHERE object_id = OBJECT_ID(N'sys.columns')
                        AND name = N'generated_always_type'
                )
                    SET @CategoriesColumnFeaturePredicate += N' OR c.generated_always_type <> 0';

                IF EXISTS (
                    SELECT 1
                    FROM sys.all_columns
                    WHERE object_id = OBJECT_ID(N'sys.columns')
                        AND name = N'encryption_type'
                )
                    SET @CategoriesColumnFeaturePredicate += N' OR c.encryption_type IS NOT NULL';

                IF EXISTS (
                    SELECT 1
                    FROM sys.all_columns
                    WHERE object_id = OBJECT_ID(N'sys.columns')
                        AND name = N'is_masked'
                )
                    SET @CategoriesColumnFeaturePredicate += N' OR c.is_masked = 1';

                IF EXISTS (
                    SELECT 1
                    FROM sys.all_columns
                    WHERE object_id = OBJECT_ID(N'sys.columns')
                        AND name = N'is_dropped_ledger_column'
                )
                    SET @CategoriesColumnFeaturePredicate += N' OR c.is_dropped_ledger_column = 1';

                IF @CategoriesColumnFeaturePredicate <> N''
                BEGIN
                    DECLARE @CategoriesColumnFeatureSql nvarchar(max) =
                        N'IF EXISTS (
                            SELECT 1
                            FROM sys.columns AS c
                            WHERE c.object_id = @ObjectId
                                AND (' + STUFF(@CategoriesColumnFeaturePredicate, 1, 4, N'') + N')
                        )
                        BEGIN
                            THROW 51022, N''Categories reconciliation stopped: a dbo.Categories column uses an unsupported SQL Server feature.'', 1;
                        END;';

                    EXEC sys.sp_executesql
                        @CategoriesColumnFeatureSql,
                        N'@ObjectId int',
                        @ObjectId = @CategoriesObjectId;
                END;

                IF (SELECT COUNT(*) FROM sys.columns WHERE object_id = @CategoriesObjectId) <> 3
                    OR NOT EXISTS (
                        SELECT 1
                        FROM sys.columns
                        WHERE object_id = @CategoriesObjectId
                            AND name = N'Id'
                            AND system_type_id = 56
                            AND user_type_id = 56
                            AND is_nullable = 0
                            AND is_identity = 1
                            AND is_computed = 0
                            AND default_object_id = 0
                            AND rule_object_id = 0
                    )
                    OR NOT EXISTS (
                        SELECT 1
                        FROM sys.identity_columns
                        WHERE object_id = @CategoriesObjectId
                            AND name = N'Id'
                            AND CONVERT(bigint, seed_value) = 1
                            AND CONVERT(bigint, increment_value) = 1
                    )
                    OR NOT EXISTS (
                        SELECT 1
                        FROM sys.columns
                        WHERE object_id = @CategoriesObjectId
                            AND name = N'Nom'
                            AND system_type_id = 231
                            AND user_type_id = 231
                            AND max_length = 200
                            AND is_nullable = 0
                            AND is_identity = 0
                            AND is_computed = 0
                            AND default_object_id = 0
                            AND rule_object_id = 0
                    )
                    OR NOT EXISTS (
                        SELECT 1
                        FROM sys.columns
                        WHERE object_id = @CategoriesObjectId
                            AND name = N'Description'
                            AND system_type_id = 231
                            AND user_type_id = 231
                            AND max_length = 1000
                            AND is_nullable = 1
                            AND is_identity = 0
                            AND is_computed = 0
                            AND default_object_id = 0
                            AND rule_object_id = 0
                    )
                BEGIN
                    THROW 51008, N'Categories reconciliation stopped: dbo.Categories has an unexpected column or identity definition.', 1;
                END;

                IF (
                    SELECT COUNT(*)
                    FROM sys.indexes
                    WHERE object_id = @CategoriesObjectId
                        AND index_id > 0
                ) <> 1
                    OR NOT EXISTS (
                        SELECT 1
                        FROM sys.indexes AS i
                        WHERE i.object_id = @CategoriesObjectId
                            AND i.name = N'PK_Categories'
                            AND i.type = 1
                            AND i.is_primary_key = 1
                            AND i.is_unique = 1
                            AND i.is_disabled = 0
                            AND (
                                SELECT COUNT(*)
                                FROM sys.index_columns AS ic
                                WHERE ic.object_id = i.object_id
                                    AND ic.index_id = i.index_id
                            ) = 1
                            AND EXISTS (
                                SELECT 1
                                FROM sys.index_columns AS ic
                                INNER JOIN sys.columns AS c
                                    ON c.object_id = ic.object_id
                                    AND c.column_id = ic.column_id
                                WHERE ic.object_id = i.object_id
                                    AND ic.index_id = i.index_id
                                    AND c.name = N'Id'
                                    AND ic.key_ordinal = 1
                                    AND ic.is_included_column = 0
                            )
                    )
                    OR EXISTS (
                        SELECT 1
                        FROM sys.check_constraints
                        WHERE parent_object_id = @CategoriesObjectId
                    )
                    OR EXISTS (
                        SELECT 1
                        FROM sys.default_constraints
                        WHERE parent_object_id = @CategoriesObjectId
                    )
                    OR EXISTS (
                        SELECT 1
                        FROM sys.foreign_keys
                        WHERE parent_object_id = @CategoriesObjectId
                    )
                    OR EXISTS (
                        SELECT 1
                        FROM sys.triggers
                        WHERE parent_id = @CategoriesObjectId
                    )
                BEGIN
                    THROW 51009, N'Categories reconciliation stopped: dbo.Categories has an unexpected key, constraint, foreign key, index, or trigger.', 1;
                END;

                DECLARE @CategoriesForeignKeyCount int = (
                    SELECT COUNT(*)
                    FROM sys.foreign_keys
                    WHERE referenced_object_id = @CategoriesObjectId
                );

                IF @CategoriesForeignKeyCount NOT IN (0, 2)
                BEGIN
                    THROW 51010, N'Categories reconciliation stopped: the number of foreign keys referencing dbo.Categories is unexpected.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM sys.foreign_keys AS fk
                    WHERE fk.referenced_object_id = @CategoriesObjectId
                        AND NOT (
                            (
                                fk.name = N'FK_Tickets_Categories_CategorieId'
                                AND fk.parent_object_id = @TicketsObjectId
                            )
                            OR (
                                fk.name = N'FK_Interventions_Categories_CategorieId'
                                AND fk.parent_object_id = @InterventionsObjectId
                            )
                        )
                )
                    OR EXISTS (
                        SELECT 1
                        FROM sys.foreign_keys AS fk
                        WHERE fk.referenced_object_id = @CategoriesObjectId
                            AND (
                                fk.is_disabled = 1
                                OR fk.is_not_trusted = 1
                                OR fk.is_not_for_replication = 1
                                OR fk.delete_referential_action <> 0
                                OR fk.update_referential_action <> 0
                                OR (
                                    SELECT COUNT(*)
                                    FROM sys.foreign_key_columns AS fkc
                                    WHERE fkc.constraint_object_id = fk.object_id
                                ) <> 1
                                OR NOT EXISTS (
                                    SELECT 1
                                    FROM sys.foreign_key_columns AS fkc
                                    INNER JOIN sys.columns AS pc
                                        ON pc.object_id = fkc.parent_object_id
                                        AND pc.column_id = fkc.parent_column_id
                                    INNER JOIN sys.columns AS rc
                                        ON rc.object_id = fkc.referenced_object_id
                                        AND rc.column_id = fkc.referenced_column_id
                                    WHERE fkc.constraint_object_id = fk.object_id
                                        AND pc.name = N'CategorieId'
                                        AND rc.name = N'Id'
                                )
                            )
                    )
                BEGIN
                    THROW 51011, N'Categories reconciliation stopped: an unexpected foreign key references dbo.Categories.', 1;
                END;

                IF @CategoriesForeignKeyCount = 2
                    AND (
                        NOT EXISTS (
                            SELECT 1
                            FROM sys.foreign_keys
                            WHERE name = N'FK_Tickets_Categories_CategorieId'
                                AND parent_object_id = @TicketsObjectId
                                AND referenced_object_id = @CategoriesObjectId
                        )
                        OR NOT EXISTS (
                            SELECT 1
                            FROM sys.foreign_keys
                            WHERE name = N'FK_Interventions_Categories_CategorieId'
                                AND parent_object_id = @InterventionsObjectId
                                AND referenced_object_id = @CategoriesObjectId
                        )
                    )
                BEGIN
                    THROW 51012, N'Categories reconciliation stopped: the expected Tickets and Interventions foreign keys are incomplete.', 1;
                END;

                DECLARE @ExpectedCategories TABLE (
                    Id int NOT NULL,
                    Nom nvarchar(100) NOT NULL,
                    Description nvarchar(500) NULL
                );

                INSERT INTO @ExpectedCategories (Id, Nom, Description)
                VALUES
                    (1, N'HelpDesk / Support', N'Support technique et assistance utilisateur'),
                    (2, N'Developpement', N'Developpement et maintenance applicative'),
                    (3, N'Infrastructure', N'Infrastructure reseau et systemes (ITANIS: Windows)');

                IF (SELECT COUNT_BIG(*) FROM dbo.Categories) <> 3
                    OR EXISTS (
                        SELECT 1
                        FROM @ExpectedCategories AS e
                        WHERE NOT EXISTS (
                            SELECT 1
                            FROM dbo.Categories AS c
                            WHERE c.Id = e.Id
                                AND CONVERT(varbinary(max), c.Nom) = CONVERT(varbinary(max), e.Nom)
                                AND (
                                    (c.Description IS NULL AND e.Description IS NULL)
                                    OR (
                                        c.Description IS NOT NULL
                                        AND e.Description IS NOT NULL
                                        AND CONVERT(varbinary(max), c.Description) = CONVERT(varbinary(max), e.Description)
                                    )
                                )
                        )
                    )
                BEGIN
                    THROW 51013, N'Categories reconciliation stopped: dbo.Categories does not contain exactly the rows seeded by InitialCreate.', 1;
                END;

                IF @CategoriesForeignKeyCount = 0
                    AND (
                        EXISTS (
                            SELECT 1
                            FROM dbo.Tickets AS t
                            WHERE NOT EXISTS (
                                SELECT 1
                                FROM dbo.Categories AS c
                                WHERE c.Id = t.CategorieId
                            )
                        )
                        OR EXISTS (
                            SELECT 1
                            FROM dbo.Interventions AS i
                            WHERE NOT EXISTS (
                                SELECT 1
                                FROM dbo.Categories AS c
                                WHERE c.Id = i.CategorieId
                            )
                        )
                    )
                BEGIN
                    THROW 51023, N'Categories reconciliation stopped: Tickets or Interventions contains an orphan CategorieId.', 1;
                END;

                IF @CategoriesForeignKeyCount = 2
                BEGIN
                    EXEC sys.sp_executesql N'
                        ALTER TABLE [dbo].[Tickets] DROP CONSTRAINT [FK_Tickets_Categories_CategorieId];
                        ALTER TABLE [dbo].[Interventions] DROP CONSTRAINT [FK_Interventions_Categories_CategorieId];';
                END;

                DROP TABLE [dbo].[Categories];
            END;", suppressTransaction: false);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        throw new InvalidOperationException(
            "Categories was dropped without preserving its original rows. Restore a verified database backup before reverting this migration.");
    }
}
