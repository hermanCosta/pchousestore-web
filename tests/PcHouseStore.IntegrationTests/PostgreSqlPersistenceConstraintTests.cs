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
            Assert.True(await context.Database.EnsureCreatedAsync());
            await context.Database.OpenConnectionAsync();

            var constraints = await ReadCatalogAsync(
                context,
                """
                SELECT conname || '|' || pg_get_constraintdef(oid)
                FROM pg_constraint
                WHERE connamespace = current_schema()::regnamespace
                  AND conrelid IN (
                    'service_order_history'::regclass,
                    'deposit_application'::regclass,
                    'service_order_transfer_event'::regclass
                  )
                """);

            Assert.Contains(constraints, value => value.StartsWith("ck_service_order_history_single_source|", StringComparison.Ordinal));
            Assert.Contains(constraints, value => value.Contains("num_nonnulls", StringComparison.Ordinal));
            Assert.Contains(constraints, value => value.StartsWith("ck_deposit_application_amount_positive|", StringComparison.Ordinal));
            Assert.Contains(constraints, value => value.StartsWith("ck_transfer_event_actor_shop|", StringComparison.Ordinal));
            Assert.Contains(constraints, value => value.StartsWith("ck_transfer_event_financial_reference_shape|", StringComparison.Ordinal));

            var indexes = await ReadCatalogAsync(
                context,
                """
                SELECT indexname || '|' || indexdef
                FROM pg_indexes
                WHERE schemaname = current_schema()
                """);

            Assert.Contains(indexes, value => value.StartsWith("uq_service_order_history_event_source|", StringComparison.Ordinal));
            Assert.Contains(indexes, value => value.StartsWith("uq_service_order_history_deposit_application_source|", StringComparison.Ordinal));
            Assert.Contains(indexes, value => value.StartsWith("uq_service_order_history_transfer_event_source|", StringComparison.Ordinal));
            Assert.Contains(indexes, value => value.StartsWith("uq_transfer_event_received_per_transfer|", StringComparison.Ordinal));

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
