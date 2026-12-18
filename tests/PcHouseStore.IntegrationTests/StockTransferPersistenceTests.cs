using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.IntegrationTests;

public sealed class StockTransferPersistenceTests
{
    [PostgreSqlFact]
    public async Task DispatchAndPartialReceipt_MoveStockBetweenShopsThroughInventoryLedger()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_transfer_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(baseConnectionString))
        {
            await admin.OpenAsync();
            await using var create = admin.CreateCommand();
            create.CommandText = $"CREATE SCHEMA \"{schema}\"";
            await create.ExecuteNonQueryAsync();
        }

        try
        {
            var connection = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connection).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            var seed = await SeedAsync(context);
            var now = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);
            var transferId = await CreateTransferAsync(context, seed, 3, now);

            await InsertMovementAsync(context, seed, transferId, -3, "TRANSFER_OUT", now);
            Assert.Equal("IN_TRANSIT", await TransferStatusAsync(context, transferId));
            Assert.Equal(2, await InventoryQuantityAsync(context, seed.SourceShopId, seed.ProductId));
            Assert.Equal(0, await InventoryQuantityAsync(context, seed.DestinationShopId, seed.ProductId));

            await InsertMovementAsync(context, seed, transferId, 2, "TRANSFER_IN", now.AddMinutes(5));
            Assert.Equal("PARTIALLY_RECEIVED", await TransferStatusAsync(context, transferId));
            Assert.Equal(2, await InventoryQuantityAsync(context, seed.DestinationShopId, seed.ProductId));
            Assert.Equal(1, await TransferOutstandingAsync(context, transferId));

            await InsertMovementAsync(context, seed, transferId, 1, "TRANSFER_IN", now.AddMinutes(10));
            Assert.Equal("RECEIVED", await TransferStatusAsync(context, transferId));
            Assert.Equal(3, await InventoryQuantityAsync(context, seed.DestinationShopId, seed.ProductId));
            Assert.Equal(0, await TransferOutstandingAsync(context, transferId));
            Assert.Equal(1, await MovementCountAsync(context, transferId, "TRANSFER_OUT"));
            Assert.Equal(2, await MovementCountAsync(context, transferId, "TRANSFER_IN"));
        }
        finally
        {
            await using var admin = new NpgsqlConnection(baseConnectionString);
            await admin.OpenAsync();
            await using var drop = admin.CreateCommand();
            drop.CommandText = $"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE";
            await drop.ExecuteNonQueryAsync();
        }
    }

    private static async Task<Seed> SeedAsync(PcHouseStoreDbContext context)
    {
        var now = DateTime.UtcNow;
        var company = new CompanyRecord
        {
            Name = "Stock Transfer Test",
            Address = "Test",
            ContactOne = "Test",
            IsActive = true
        };
        context.Companies.Add(company);
        await context.SaveChangesAsync();

        var source = new ShopRecord
        {
            CompanyId = company.Id,
            Code = "SOURCE",
            Name = "Source Shop",
            IsActive = true
        };
        var destination = new ShopRecord
        {
            CompanyId = company.Id,
            Code = "DEST",
            Name = "Destination Shop",
            IsActive = true
        };
        var employee = new EmployeeRecord
        {
            CompanyId = company.Id,
            EmployeeCode = "employee",
            PasswordHash = "unused",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        var category = new ProductCategoryRecord
        {
            CompanyId = company.Id,
            Name = "Transfer Products",
            Code = "TRANSFER",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        context.AddRange(source, destination, employee, category);
        await context.SaveChangesAsync();

        var product = new CatalogItemRecord
        {
            CompanyId = company.Id,
            Kind = "PRODUCT",
            Name = "Transfer Product",
            ListPrice = 10m,
            ProductCategoryId = category.Id,
            InventoryTrackingMode = "QUANTITY",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        context.CatalogItems.Add(product);
        await context.SaveChangesAsync();

        var sourceInventory = new ShopInventoryRecord
        {
            CompanyId = company.Id,
            ShopId = source.Id,
            ProductCatalogItemId = product.Id,
            IsQuantityTrackedProduct = true,
            QuantityOnHand = 0,
            QuantityReserved = 0
        };
        context.ShopInventories.Add(sourceInventory);
        await context.SaveChangesAsync();

        context.InventoryMovements.Add(new InventoryMovementRecord
        {
            CompanyId = company.Id,
            ShopId = source.Id,
            ProductCatalogItemId = product.Id,
            ShopInventoryId = sourceInventory.Id,
            QuantityDelta = 5,
            MovementKind = "RECEIPT",
            EmployeeId = employee.Id,
            OccurredAt = now,
            Reason = "Initial stock for transfer test"
        });
        sourceInventory.QuantityOnHand = 5;
        await context.SaveChangesAsync();

        return new Seed(company.Id, source.Id, destination.Id, employee.Id, product.Id, sourceInventory.Id);
    }

    private static async Task<long> CreateTransferAsync(
        PcHouseStoreDbContext context, Seed seed, int quantity, DateTime createdAt)
    {
        var connection = context.Database.GetDbConnection();
        await using var transaction = await context.Database.BeginTransactionAsync();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = """
            INSERT INTO stock_transfer
                (company_id, source_shop_id, destination_shop_id, status,
                 created_by_employee_id, created_at)
            VALUES (@company, @source, @destination, 'DRAFT', @employee, @created)
            RETURNING id
            """;
        Add(command, "company", NpgsqlDbType.Bigint, seed.CompanyId);
        Add(command, "source", NpgsqlDbType.Bigint, seed.SourceShopId);
        Add(command, "destination", NpgsqlDbType.Bigint, seed.DestinationShopId);
        Add(command, "employee", NpgsqlDbType.Bigint, seed.EmployeeId);
        Add(command, "created", NpgsqlDbType.TimestampTz, createdAt);
        var id = Convert.ToInt64(await command.ExecuteScalarAsync());

        await using var line = connection.CreateCommand();
        line.Transaction = transaction.GetDbTransaction();
        line.CommandText = """
            INSERT INTO stock_transfer_line
                (transfer_id, company_id, source_shop_id, destination_shop_id,
                 product_catalog_item_id, is_quantity_tracked_product, quantity_requested)
            VALUES (@transfer, @company, @source, @destination, @product, TRUE, @quantity)
            """;
        Add(line, "transfer", NpgsqlDbType.Bigint, id);
        Add(line, "company", NpgsqlDbType.Bigint, seed.CompanyId);
        Add(line, "source", NpgsqlDbType.Bigint, seed.SourceShopId);
        Add(line, "destination", NpgsqlDbType.Bigint, seed.DestinationShopId);
        Add(line, "product", NpgsqlDbType.Bigint, seed.ProductId);
        Add(line, "quantity", NpgsqlDbType.Integer, quantity);
        await line.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
        return id;
    }

    private static async Task InsertMovementAsync(
        PcHouseStoreDbContext context, Seed seed, long transferId,
        int delta, string kind, DateTime occurredAt)
    {
        var connection = context.Database.GetDbConnection();
        await using var transaction = await context.Database.BeginTransactionAsync();
        if (kind == "TRANSFER_IN")
        {
            await using var ensureInventory = connection.CreateCommand();
            ensureInventory.Transaction = transaction.GetDbTransaction();
            ensureInventory.CommandText = """
                INSERT INTO shop_inventory
                    (company_id, shop_id, product_catalog_item_id, is_quantity_tracked_product,
                     quantity_on_hand, quantity_reserved)
                VALUES (@company, @shop, @product, TRUE, 0, 0)
                ON CONFLICT (shop_id, product_catalog_item_id) DO NOTHING
                """;
            Add(ensureInventory, "company", NpgsqlDbType.Bigint, seed.CompanyId);
            Add(ensureInventory, "shop", NpgsqlDbType.Bigint, seed.DestinationShopId);
            Add(ensureInventory, "product", NpgsqlDbType.Bigint, seed.ProductId);
            await ensureInventory.ExecuteNonQueryAsync();
        }

        await using var command = connection.CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = """
            INSERT INTO inventory_movement
                (company_id, shop_id, product_catalog_item_id, shop_inventory_id,
                 quantity_delta, movement_kind, employee_id, occurred_at, reason, stock_transfer_line_id)
            SELECT @company, @shop, @product, inventory.id,
                   @delta, @kind, @employee, @occurred, 'Transfer test movement', line.id
            FROM stock_transfer_line line
            JOIN shop_inventory inventory
              ON inventory.shop_id = @shop
             AND inventory.company_id = @company
             AND inventory.product_catalog_item_id = @product
            WHERE line.transfer_id = @transfer AND line.company_id = @company
              AND line.product_catalog_item_id = @product
            """;
        Add(command, "company", NpgsqlDbType.Bigint, seed.CompanyId);
        Add(command, "shop", NpgsqlDbType.Bigint,
            kind == "TRANSFER_OUT" ? seed.SourceShopId : seed.DestinationShopId);
        Add(command, "product", NpgsqlDbType.Bigint, seed.ProductId);
        Add(command, "delta", NpgsqlDbType.Integer, delta);
        Add(command, "kind", NpgsqlDbType.Varchar, kind);
        Add(command, "employee", NpgsqlDbType.Bigint, seed.EmployeeId);
        Add(command, "occurred", NpgsqlDbType.TimestampTz, occurredAt);
        Add(command, "transfer", NpgsqlDbType.Bigint, transferId);
        var affected = await command.ExecuteNonQueryAsync();
        Assert.Equal(1, affected);
        await transaction.CommitAsync();
    }

    private static async Task<string> TransferStatusAsync(PcHouseStoreDbContext context, long transferId) =>
        (string)(await ScalarAsync(context, "SELECT status FROM stock_transfer WHERE id = @id", transferId))!;

    private static async Task<int> InventoryQuantityAsync(PcHouseStoreDbContext context, long shopId, long productId)
    {
        var connection = context.Database.GetDbConnection();
        var closeConnection = connection.State != ConnectionState.Open;
        if (closeConnection)
            await connection.OpenAsync();

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT quantity_on_hand FROM shop_inventory
                WHERE shop_id = @shop AND product_catalog_item_id = @product
                """;
            Add(command, "shop", NpgsqlDbType.Bigint, shopId);
            Add(command, "product", NpgsqlDbType.Bigint, productId);
            return Convert.ToInt32(await command.ExecuteScalarAsync());
        }
        finally
        {
            if (closeConnection)
                await connection.CloseAsync();
        }
    }

    private static async Task<int> TransferOutstandingAsync(PcHouseStoreDbContext context, long transferId)
    {
        var value = await ScalarAsync(context,
            "SELECT COALESCE(SUM(quantity_dispatched - quantity_received), 0) FROM stock_transfer_line WHERE transfer_id = @id",
            transferId);
        return Convert.ToInt32(value);
    }

    private static async Task<int> MovementCountAsync(PcHouseStoreDbContext context, long transferId, string kind)
    {
        var value = await ScalarAsync(context, """
            SELECT COUNT(*) FROM inventory_movement movement
            JOIN stock_transfer_line line ON line.id = movement.stock_transfer_line_id
            WHERE line.transfer_id = @id AND movement.movement_kind = @kind
            """, transferId, kind);
        return Convert.ToInt32(value);
    }

    private static async Task<object?> ScalarAsync(
        PcHouseStoreDbContext context, string sql, long id, string? kind = null)
    {
        var connection = context.Database.GetDbConnection();
        var closeConnection = connection.State != ConnectionState.Open;
        if (closeConnection)
            await connection.OpenAsync();

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            Add(command, "id", NpgsqlDbType.Bigint, id);
            if (sql.Contains("@kind", StringComparison.Ordinal))
                Add(command, "kind", NpgsqlDbType.Varchar, kind!);
            return await command.ExecuteScalarAsync();
        }
        finally
        {
            if (closeConnection)
                await connection.CloseAsync();
        }
    }

    private static void Add(DbCommand command, string name, NpgsqlDbType type, object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });

    private sealed record Seed(
        long CompanyId, long SourceShopId, long DestinationShopId,
        long EmployeeId, long ProductId, long SourceInventoryId);
}
