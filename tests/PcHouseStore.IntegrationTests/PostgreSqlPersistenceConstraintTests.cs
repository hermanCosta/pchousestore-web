using Microsoft.EntityFrameworkCore;
using Npgsql;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.IntegrationTests;

public sealed class PostgreSqlPersistenceConstraintTests
{
    [PostgreSqlFact]
    public async Task PostgreSqlSchema_EnforcesHistoryDepositAndTransferConstraints()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING");
        Assert.False(string.IsNullOrWhiteSpace(baseConnectionString));

        var schema = $"pc_house_store_test_{Guid.NewGuid():N}";
        await using (var adminConnection = new NpgsqlConnection(baseConnectionString))
        {
            await adminConnection.OpenAsync();
            await using var createSchema = adminConnection.CreateCommand();
            createSchema.CommandText = $"CREATE SCHEMA \"{schema}\"";
            await createSchema.ExecuteNonQueryAsync();
        }

        try
        {
            var connectionString = new NpgsqlConnectionStringBuilder(baseConnectionString)
            {
                SearchPath = schema
            }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
                .UseNpgsql(connectionString)
                .Options;

            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            await context.Database.OpenConnectionAsync();

            var appendOnlyTriggers = await ReadCatalogAsync(
                context,
                """
                SELECT t.tgname || '|' || c.relname
                FROM pg_trigger t
                JOIN pg_class c ON c.oid = t.tgrelid
                WHERE c.relnamespace = current_schema()::regnamespace
                  AND NOT t.tgisinternal
                  AND left(t.tgname, 4) = 'trg_'
                ORDER BY c.relname, t.tgname
                """);

            Assert.Equal(68, appendOnlyTriggers.Length);
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains(
                    "trg_stock_transfer_discrepancy_guard|stock_transfer_discrepancy",
                    StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains(
                    "trg_inventory_movement_validate_stock_return_in|inventory_movement",
                    StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_service_order_history_no_new_corrections|service_order_history", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_inventory_movement_validate_reversal|inventory_movement", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_sale_item_locked_after_reservation|sale_item", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_payment_transaction_insert_guard|payment_transaction", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_payment_transaction_mutation_guard|payment_transaction", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_financial_reconciliation_run_guard|financial_reconciliation_run", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_financial_reconciliation_finding_guard|financial_reconciliation_finding", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_payment_allocation_mutation_guard|payment_allocation", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_payment_transaction_integrity|payment_transaction", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_payment_allocation_integrity|payment_allocation", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_service_deposit_event_append_only|service_deposit_event", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_service_deposit_event_no_truncate|service_deposit_event", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_service_deposit_event_source_integrity|service_deposit_event", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_payment_transaction_requires_deposit_event|payment_transaction", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_stock_transfer_header_guard|stock_transfer", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_stock_transfer_line_guard|stock_transfer_line", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_stock_transfer_unit_line_guard|stock_transfer_unit_line", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_stock_transfer_unit_discrepancy_guard|stock_transfer_unit_discrepancy", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_stock_transfer_status_after_quantity_receipt|inventory_movement", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_inventory_movement_apply_stock_transfer|inventory_movement", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_deposit_application_requires_event|deposit_application", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_daily_closing_immutable|daily_closing", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_daily_closing_cash_count_append_only|daily_closing_cash_count", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_cash_movement_append_only|cash_movement", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_daily_closing_correction_append_only|daily_closing_correction", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_cash_movement_requires_open_closing|cash_movement", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_daily_closing_count_requires_open|daily_closing_cash_count", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_daily_closing_correction_requires_closed|daily_closing_correction", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_daily_closing_count_total_matches|daily_closing", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_stock_return_header_scope|stock_return", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_stock_return_no_update_delete|stock_return", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_stock_return_no_truncate|stock_return", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_stock_return_line_no_update_delete|stock_return_line", StringComparison.Ordinal));
            Assert.Contains(appendOnlyTriggers, value =>
                value.Contains("trg_stock_return_line_no_truncate|stock_return_line", StringComparison.Ordinal));

            var appendOnlyFunction = await ReadCatalogAsync(
                context,
                """
                SELECT CASE
                    WHEN to_regprocedure(format('%I.prevent_append_only_mutation()', current_schema())) IS NOT NULL
                    THEN 'present'
                    ELSE 'missing'
                END
                """);

            Assert.Equal("present", Assert.Single(appendOnlyFunction));

            var correctionInsertGuard = await ReadCatalogAsync(
                context,
                "SELECT CASE WHEN to_regprocedure(format('%I.prevent_new_service_order_history_correction()', current_schema())) IS NOT NULL THEN 'present' ELSE 'missing' END");
            Assert.Equal("present", Assert.Single(correctionInsertGuard));

            foreach (var table in new[]
            {
                "service_order_history",
                "service_order_event",
                "deposit_application",
                "service_order_transfer_event",
                "service_order_transfer_financial_event"
            })
            {
                await AssertAppendOnlyViolationAsync(context, $"UPDATE {table} SET id = id");
                await AssertAppendOnlyViolationAsync(context, $"DELETE FROM {table}");
                await AssertAppendOnlyViolationAsync(context, $"TRUNCATE TABLE {table} CASCADE");
            }

            var constraints = await ReadCatalogAsync(
                context,
                """
                SELECT conname || '|' || pg_get_constraintdef(oid)
                FROM pg_constraint
                WHERE connamespace = current_schema()::regnamespace
                  AND conrelid IN (
                    'service_order_history'::regclass,
                    'deposit_application'::regclass,
                    'service_order_transfer_event'::regclass,
                    'stock_return_line'::regclass,
                    'stock_transfer_discrepancy'::regclass
                  )
                """);

            Assert.Contains(constraints, value => value.StartsWith("ck_service_order_history_single_source|", StringComparison.Ordinal));
            Assert.Contains(constraints, value => value.Contains("num_nonnulls", StringComparison.Ordinal));
            Assert.Contains(constraints, value => value.StartsWith("ck_deposit_application_amount_positive|", StringComparison.Ordinal));
            Assert.Contains(constraints, value => value.StartsWith("ck_transfer_event_actor_shop|", StringComparison.Ordinal));
            Assert.Contains(constraints, value => value.StartsWith("ck_transfer_event_financial_reference_shape|", StringComparison.Ordinal));
            Assert.Contains(constraints, value => value.StartsWith("ck_stock_return_line_source_xor|", StringComparison.Ordinal));
            Assert.Contains(constraints, value => value.StartsWith("ck_stock_return_line_inspection|", StringComparison.Ordinal));
            Assert.Contains(
                constraints,
                value => value.StartsWith("ck_stock_transfer_discrepancy_resolution|", StringComparison.Ordinal));

            var indexes = await ReadCatalogAsync(
                context,
                """
                SELECT indexname || '|' || indexdef
                FROM pg_indexes
                WHERE schemaname = current_schema()
                """);

            Assert.Contains(indexes, value => value.StartsWith("uq_service_order_history_event_source|", StringComparison.Ordinal));
            Assert.Contains(indexes, value => value.StartsWith("uq_service_order_history_payment_transaction_source|", StringComparison.Ordinal));
            Assert.Contains(indexes, value => value.StartsWith("uq_service_order_history_deposit_application_source|", StringComparison.Ordinal));
            Assert.Contains(indexes, value => value.StartsWith("uq_service_order_history_transfer_event_source|", StringComparison.Ordinal));
            Assert.Contains(indexes, value => value.StartsWith("uq_transfer_event_received_per_transfer|", StringComparison.Ordinal));

            var correctionForeignKey = await ReadCatalogAsync(
                context,
                """
                SELECT conname || '|' || condeferrable::text
                FROM pg_constraint
                WHERE conrelid = 'service_order_history'::regclass
                  AND contype = 'f'
                  AND confrelid = 'service_order_history'::regclass
                """);
            Assert.Single(correctionForeignKey);
            Assert.EndsWith("|false", correctionForeignKey[0], StringComparison.Ordinal);

            await AssertCheckViolationAsync(
                context,
                """
                INSERT INTO service_order_history
                    (id, company_id, service_order_id, shop_id, employee_id,
                     employee_name_snapshot, entry_type, description,
                     service_order_event_id, deposit_application_id, created_at)
                VALUES
                    (1, 1, 1, 1, 1, 'Employee', 'MANUAL_NOTE', 'Invalid source shape',
                     10, 20, now())
                """,
                "ck_service_order_history_single_source");

            await AssertCorrectionInsertDisabledAsync(
                context,
                """
                INSERT INTO service_order_history
                    (id, company_id, service_order_id, shop_id, employee_id,
                     employee_name_snapshot, entry_type, description,
                     corrects_history_entry_id, created_at)
                VALUES (4, 1, 1, 1, 1, 'Employee', 'CORRECTION', 'Self correction', 4, now())
                """);

            await AssertCheckViolationAsync(
                context,
                """
                INSERT INTO stock_transfer_discrepancy
                    (transfer_id, company_id, discrepancy_type, expected_quantity,
                     observed_quantity, reason, employee_id, reported_at, status,
                     resolved_at, resolved_by_employee_id, resolution_reason)
                VALUES
                    (1, 1, 'OTHER', 1, 1, 'Observed discrepancy', 1, now(),
                     'RESOLVED_BY_RECEIPT', now(), 1, NULL)
                """,
                "ck_stock_transfer_discrepancy_resolution");

            await AssertCheckViolationAsync(
                context,
                """
                INSERT INTO deposit_application
                    (id, company_id, shop_id, service_deposit_id, service_order_id,
                     amount_applied, employee_id, applied_at)
                VALUES (1, 1, 1, 1, 1, 0, 1, now())
                """,
                "ck_deposit_application_amount_positive");

            await AssertCheckViolationAsync(
                context,
                """
                INSERT INTO service_order_transfer_event
                    (id, company_id, service_order_transfer_id, service_order_id,
                     source_shop_id, destination_shop_id, actor_shop_id, event_type,
                     employee_id, employee_name_snapshot, occurred_at)
                VALUES (1, 1, 1, 1, 1, 2, 3, 'TRANSFER_DISPATCHED',
                        1, 'Employee', now())
                """,
                "ck_transfer_event_actor_shop");

            await AssertCheckViolationAsync(
                context,
                """
                INSERT INTO service_order_transfer_event
                    (id, company_id, service_order_transfer_id, service_order_id,
                     source_shop_id, destination_shop_id, actor_shop_id, event_type,
                     employee_id, employee_name_snapshot, financial_event_id, occurred_at)
                VALUES (2, 1, 1, 1, 1, 2, 2, 'TRANSFER_RECEIVED',
                        1, 'Employee', NULL, now())
                """,
                "ck_transfer_event_financial_reference_shape");

            await AssertForeignKeyViolationAsync(
                context,
                """
                INSERT INTO service_order_history
                    (id, company_id, service_order_id, shop_id, employee_id,
                     employee_name_snapshot, entry_type, description, created_at)
                VALUES (3, 1, 999, 999, 999, 'Employee', 'MANUAL_NOTE', 'Missing parents', now())
                """);
        }
        finally
        {
            await using var cleanupConnection = new NpgsqlConnection(baseConnectionString);
            await cleanupConnection.OpenAsync();
            await using var dropSchema = cleanupConnection.CreateCommand();
            dropSchema.CommandText = $"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE";
            await dropSchema.ExecuteNonQueryAsync();
        }
    }

    private static async Task<string[]> ReadCatalogAsync(
        PcHouseStoreDbContext context,
        string sql)
    {
        var connection = context.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var values = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            values.Add(reader.GetString(0));
        }

        return values.ToArray();
    }

    private static async Task AssertCheckViolationAsync(
        PcHouseStoreDbContext context,
        string sql,
        string expectedConstraint)
    {
        var exception = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await using var command = context.Database.GetDbConnection().CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        });

        Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
        Assert.Equal(expectedConstraint, exception.ConstraintName);
    }

    private static async Task AssertAppendOnlyViolationAsync(
        PcHouseStoreDbContext context,
        string sql)
    {
        var exception = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await using var command = context.Database.GetDbConnection().CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        });

        Assert.Equal("55000", exception.SqlState);
        Assert.Contains("append-only", exception.MessageText, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task AssertCorrectionInsertDisabledAsync(
        PcHouseStoreDbContext context,
        string sql)
    {
        var exception = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await using var command = context.Database.GetDbConnection().CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        });

        Assert.Equal("55000", exception.SqlState);
        Assert.Contains("corrections are disabled", exception.MessageText, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task AssertForeignKeyViolationAsync(
        PcHouseStoreDbContext context,
        string sql)
    {
        var exception = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await using var command = context.Database.GetDbConnection().CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        });

        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, exception.SqlState);
    }
}

public sealed class PostgreSqlFactAttribute : FactAttribute
{
    public PostgreSqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(
                Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")))
        {
            Skip = "Set PC_HOUSESTORE_TEST_CONNECTION_STRING to run PostgreSQL-backed persistence tests.";
        }
    }
}
