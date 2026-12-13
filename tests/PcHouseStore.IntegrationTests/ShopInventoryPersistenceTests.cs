using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.IntegrationTests;

public sealed class ShopInventoryPersistenceTests
{
    [Fact]
    public void InventoryModel_MapsQuantityOnlyTenantScopedLedger()
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=localhost;Database=pchousestore_model_test;Username=test;Password=test")
            .Options;
        using var context = new PcHouseStoreDbContext(options);

        var catalog = context.Model.FindEntityType("PcHouseStore.Infrastructure.Persistence.Entities.CatalogItemRecord");
        Assert.NotNull(catalog);
        var eligibilityKey = Assert.Single(catalog!.GetKeys(), key =>
            key.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { "Id", "CompanyId", "IsQuantityTrackedProduct" }));
        Assert.Equal("ak_catalog_item_quantity_stock_eligibility", eligibilityKey.GetName());
        var eligibility = catalog.FindProperty("IsQuantityTrackedProduct")!;
        Assert.False(eligibility.IsNullable);
        Assert.Contains("kind = 'PRODUCT'", eligibility.GetComputedColumnSql());

        var inventory = context.Model.FindEntityType("PcHouseStore.Infrastructure.Persistence.Entities.ShopInventoryRecord");
        Assert.NotNull(inventory);
        Assert.Equal("shop_inventory", inventory!.GetTableName());
        Assert.Equal("quantity_on_hand", inventory.FindProperty("QuantityOnHand")!.GetColumnName());
        Assert.Equal("quantity_reserved", inventory.FindProperty("QuantityReserved")!.GetColumnName());
        var inventoryScopeKey = Assert.Single(inventory.GetKeys(), key =>
            key.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { "Id", "ShopId", "CompanyId", "ProductCatalogItemId" }));
        Assert.Equal("ak_shop_inventory_scope_product", inventoryScopeKey.GetName());

        var movement = context.Model.FindEntityType("PcHouseStore.Infrastructure.Persistence.Entities.InventoryMovementRecord");
        Assert.NotNull(movement);
        Assert.Equal("inventory_movement", movement!.GetTableName());
        Assert.Contains(movement.GetIndexes(), index =>
            index.GetDatabaseName() == "ix_inventory_movement_shop_product_time" &&
            index.IsDescending.SequenceEqual(new[] { false, false, true, true }));
    }

    [PostgreSqlFact]
    public async Task InventoryMigration_EnforcesEligibilityAppendOnlyAndLedgerBalance()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING");
        Assert.False(string.IsNullOrWhiteSpace(baseConnectionString));
        var schema = $"pc_house_store_inventory_{Guid.NewGuid():N}";

        await using (var admin = new NpgsqlConnection(baseConnectionString))
        {
            await admin.OpenAsync();
            await using var create = admin.CreateCommand();
            create.CommandText = $"CREATE SCHEMA \"{schema}\"";
            await create.ExecuteNonQueryAsync();
        }

        try
        {
            var connectionString = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connectionString).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            await context.Database.OpenConnectionAsync();

            await ExecuteAsync(context, """
                INSERT INTO company (id, name, address, contact_one, country_code, default_currency_code, time_zone, is_active)
                VALUES (1, 'Test Company', 'Address', 'Contact', 'IE', 'EUR', 'Europe/Dublin', TRUE);
                INSERT INTO shop (id, company_id, code, name, time_zone, is_active, next_service_order_display_number)
                VALUES (10, 1, 'MAIN', 'Main Shop', 'Europe/Dublin', TRUE, 1);
                INSERT INTO employee (id, company_id, employee_code, password_hash, is_active, must_change_password_at_next_use, credential_version, created_at, updated_at)
                VALUES (20, 1, 'EMP001', 'hash', TRUE, FALSE, 1, now(), now());
                INSERT INTO product_category (id, company_id, name, code, is_active, created_at, updated_at)
                VALUES (30, 1, 'Hardware', 'HARDWARE', TRUE, now(), now());
                INSERT INTO catalog_item (id, company_id, kind, name, list_price, product_category_id, inventory_tracking_mode, requires_bad_sector_count, is_active, created_at, updated_at)
                VALUES
                    (40, 1, 'PRODUCT', 'Quantity Product', 10, 30, 'QUANTITY', FALSE, TRUE, now(), now()),
                    (41, 1, 'PRODUCT', 'Serialized Product', 10, 30, 'SERIALIZED_UNIT', FALSE, TRUE, now(), now()),
                    (42, 1, 'SERVICE', 'Repair Service', 10, NULL, NULL, FALSE, TRUE, now(), now());
                INSERT INTO shop_inventory (id, company_id, shop_id, product_catalog_item_id, quantity_on_hand, quantity_reserved)
                VALUES (50, 1, 10, 40, 0, 0);
                """);

            await AssertForeignKeyViolationAsync(context, """
                INSERT INTO shop_inventory (id, company_id, shop_id, product_catalog_item_id)
                VALUES (51, 1, 10, 41)
                """);
            await AssertForeignKeyViolationAsync(context, """
                INSERT INTO shop_inventory (id, company_id, shop_id, product_catalog_item_id)
                VALUES (52, 1, 10, 42)
                """);

            await using (var transaction = await context.Database.BeginTransactionAsync())
            {
                await ExecuteAsync(context, """
                    UPDATE shop_inventory SET quantity_on_hand = quantity_on_hand + 3 WHERE id = 50;
                    INSERT INTO inventory_movement
                        (id, company_id, shop_id, product_catalog_item_id, shop_inventory_id,
                         quantity_delta, movement_kind, employee_id, occurred_at, reason)
                    VALUES (60, 1, 10, 40, 50, 3, 'RECEIPT', 20, now(), 'Initial receipt');
                    """);
                await transaction.CommitAsync();
            }

            var balance = await ScalarLongAsync(context, "SELECT quantity_on_hand FROM shop_inventory WHERE id = 50");
            var ledger = await ScalarLongAsync(context, "SELECT COALESCE(SUM(quantity_delta), 0) FROM inventory_movement WHERE shop_inventory_id = 50");
            Assert.Equal(3, balance);
            Assert.Equal(balance, ledger);

            await AssertAppendOnlyViolationAsync(context, "UPDATE inventory_movement SET reason = 'changed' WHERE id = 60");
            await AssertAppendOnlyViolationAsync(context, "DELETE FROM inventory_movement WHERE id = 60");
            await AssertAppendOnlyViolationAsync(context, "TRUNCATE inventory_movement");

            await using (var transaction = await context.Database.BeginTransactionAsync())
            {
                await ExecuteAsync(context, "UPDATE shop_inventory SET quantity_on_hand = 99 WHERE id = 50");
                var exception = await Assert.ThrowsAsync<PostgresException>(
                    () => ExecuteAsync(context, "SET CONSTRAINTS ALL IMMEDIATE"));
                Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
                Assert.Equal("ck_shop_inventory_ledger_balance", exception.ConstraintName);
                await transaction.RollbackAsync();
            }

            await using (var transaction = await context.Database.BeginTransactionAsync())
            {
                await ExecuteAsync(context, """
                    UPDATE shop_inventory SET quantity_on_hand = quantity_on_hand - 4 WHERE id = 50;
                    INSERT INTO inventory_movement
                        (id, company_id, shop_id, product_catalog_item_id, shop_inventory_id,
                         quantity_delta, movement_kind, employee_id, occurred_at, reason)
                    VALUES (61, 1, 10, 40, 50, -4, 'ADJUSTMENT_OUT', 20, now(), 'Write-off');
                    """);
                await transaction.CommitAsync();
            }

            Assert.Equal(-1, await ScalarLongAsync(context, "SELECT quantity_on_hand FROM shop_inventory WHERE id = 50"));
            await AssertCheckViolationAsync(context,
                "UPDATE shop_inventory SET quantity_reserved = -1 WHERE id = 50",
                "ck_shop_inventory_quantity_reserved");
            await AssertCheckViolationAsync(context, """
                INSERT INTO inventory_movement
                    (id, company_id, shop_id, product_catalog_item_id, shop_inventory_id,
                     quantity_delta, movement_kind, employee_id, occurred_at, reason)
                VALUES (62, 1, 10, 40, 50, 0, 'RECEIPT', 20, now(), 'Invalid zero movement')
                """, "ck_inventory_movement_quantity_delta");
        }
        finally
        {
            await using var cleanup = new NpgsqlConnection(baseConnectionString);
            await cleanup.OpenAsync();
            await using var drop = cleanup.CreateCommand();
            drop.CommandText = $"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE";
            await drop.ExecuteNonQueryAsync();
        }
    }

    private static async Task ExecuteAsync(PcHouseStoreDbContext context, string sql)
    {
        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = sql;
        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> ScalarLongAsync(PcHouseStoreDbContext context, string sql)
    {
        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = sql;
        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private static async Task AssertCheckViolationAsync(PcHouseStoreDbContext context, string sql, string constraint)
    {
        var exception = await Assert.ThrowsAsync<PostgresException>(async () => await ExecuteAsync(context, sql));
        Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
        Assert.Equal(constraint, exception.ConstraintName);
    }

    private static async Task AssertForeignKeyViolationAsync(PcHouseStoreDbContext context, string sql)
    {
        var exception = await Assert.ThrowsAsync<PostgresException>(async () => await ExecuteAsync(context, sql));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, exception.SqlState);
    }

    private static async Task AssertAppendOnlyViolationAsync(PcHouseStoreDbContext context, string sql)
    {
        var exception = await Assert.ThrowsAsync<PostgresException>(async () => await ExecuteAsync(context, sql));
        Assert.Equal("55000", exception.SqlState);
        Assert.Contains("append-only", exception.MessageText, StringComparison.OrdinalIgnoreCase);
    }
}
