using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.Stock.Transfers;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;
using PcHouseStore.Infrastructure.Persistence.Repositories;

namespace PcHouseStore.IntegrationTests;

public sealed class StockTransferDispatchPersistenceTests
{
    [PostgreSqlFact]
    public async Task DispatchAsync_WritesTransferOutMovementsAndReplaysIdempotently()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_transfer_dispatch_{Guid.NewGuid():N}";
        await CreateSchemaAsync(baseConnectionString, schema);

        try
        {
            var connection = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connection).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            var seed = await SeedAsync(context, 5);
            var transferId = await CreateTransferAsync(context, seed, 3);
            var repository = new StockTransferDispatchRepository(context, TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Dispatch Actor", "EMPLOYEE");
            var command = new DispatchStockTransferCommand(
                transferId, new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid());

            var dispatched = await repository.DispatchAsync(command, seed.CompanyId, seed.SourceShopId, actor);
            var replay = await repository.DispatchAsync(command, seed.CompanyId, seed.SourceShopId, actor);

            Assert.Equal("IN_TRANSIT", dispatched.Status);
            Assert.Equal(actor.EmployeeId, dispatched.DispatchedByEmployeeId);
            Assert.Equal("Dispatch Actor", dispatched.EmployeeNameSnapshot);
            Assert.Single(dispatched.Lines);
            Assert.Equal(3, dispatched.Lines[0].QuantityDispatched);
            Assert.Equal(2, await ScalarAsync(context,
                "SELECT quantity_on_hand FROM shop_inventory WHERE shop_id = @shop AND product_catalog_item_id = @product",
                ("shop", seed.SourceShopId), ("product", seed.ProductId)));
            Assert.Equal(1, await ScalarAsync(context,
                "SELECT COUNT(*) FROM inventory_movement WHERE stock_transfer_line_id = @line AND movement_kind = 'TRANSFER_OUT'",
                ("line", dispatched.Lines[0].Id)));
            Assert.Equal(-3, await ScalarAsync(context,
                "SELECT quantity_delta FROM inventory_movement WHERE stock_transfer_line_id = @line AND movement_kind = 'TRANSFER_OUT'",
                ("line", dispatched.Lines[0].Id)));
            Assert.Equal(dispatched.Id, replay.Id);
            Assert.Equal(dispatched.Status, replay.Status);
            Assert.Equal(dispatched.DispatchedByEmployeeId, replay.DispatchedByEmployeeId);
            Assert.Equal(dispatched.Lines, replay.Lines);
            Assert.Equal(1, await ScalarAsync(context,
                "SELECT COUNT(*) FROM inventory_movement WHERE movement_kind = 'TRANSFER_OUT'"));
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    [PostgreSqlFact]
    public async Task DispatchAsync_RejectsInsufficientUnreservedStockWithoutAnyMovement()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_transfer_dispatch_short_{Guid.NewGuid():N}";
        await CreateSchemaAsync(baseConnectionString, schema);

        try
        {
            var connection = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(connection).Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();
            var seed = await SeedAsync(context, 2);
            var transferId = await CreateTransferAsync(context, seed, 3);
            var repository = new StockTransferDispatchRepository(context, TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "Dispatch Actor", "EMPLOYEE");

            var exception = await Assert.ThrowsAsync<StockTransferDispatchException>(() =>
                repository.DispatchAsync(
                    new DispatchStockTransferCommand(
                        transferId, new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()),
                    seed.CompanyId, seed.SourceShopId, actor));

            Assert.Equal("stock_transfer_insufficient_stock", exception.Code);
            Assert.Equal("DRAFT", await TextAsync(context,
                "SELECT status FROM stock_transfer WHERE id = @id", ("id", transferId)));
            Assert.Equal(0, await ScalarAsync(context,
                "SELECT COUNT(*) FROM inventory_movement WHERE movement_kind = 'TRANSFER_OUT'"));
            Assert.Equal(2, await ScalarAsync(context,
                "SELECT quantity_on_hand FROM shop_inventory WHERE shop_id = @shop AND product_catalog_item_id = @product",
                ("shop", seed.SourceShopId), ("product", seed.ProductId)));
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    private static async Task CreateSchemaAsync(string connectionString, string schema)
    {
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync();
        await using var command = admin.CreateCommand();
        command.CommandText = $"CREATE SCHEMA \"{schema}\"";
        await command.ExecuteNonQueryAsync();
    }

    private static async Task DropSchemaAsync(string connectionString, string schema)
    {
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync();
        await using var command = admin.CreateCommand();
        command.CommandText = $"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE";
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<Seed> SeedAsync(PcHouseStoreDbContext context, int initialQuantity)
    {
        var now = DateTime.UtcNow;
        var company = new CompanyRecord
        {
            Name = "Stock Transfer Dispatch Test",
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

        var inventory = new ShopInventoryRecord
        {
            CompanyId = company.Id,
            ShopId = source.Id,
            ProductCatalogItemId = product.Id,
            IsQuantityTrackedProduct = true,
            QuantityOnHand = 0,
            QuantityReserved = 0
        };
        context.ShopInventories.Add(inventory);
        await context.SaveChangesAsync();
        context.InventoryMovements.Add(new InventoryMovementRecord
        {
            CompanyId = company.Id,
            ShopId = source.Id,
            ProductCatalogItemId = product.Id,
            ShopInventoryId = inventory.Id,
            QuantityDelta = initialQuantity,
            MovementKind = "RECEIPT",
            EmployeeId = employee.Id,
            OccurredAt = now,
            Reason = "Initial stock for dispatch test"
        });
        inventory.QuantityOnHand = initialQuantity;
        await context.SaveChangesAsync();

        return new Seed(company.Id, source.Id, destination.Id, employee.Id, product.Id);
    }

    private static async Task<long> CreateTransferAsync(PcHouseStoreDbContext context, Seed seed, int quantity)
    {
        var connection = context.Database.GetDbConnection();
        await using var transaction = await context.Database.BeginTransactionAsync();
        await using var header = connection.CreateCommand();
        header.Transaction = transaction.GetDbTransaction();
        header.CommandText = """
            INSERT INTO stock_transfer
                (company_id, source_shop_id, destination_shop_id, status, created_by_employee_id, created_at)
            VALUES (@company, @source, @destination, 'DRAFT', @employee, @created)
            RETURNING id
            """;
        Add(header, "company", NpgsqlDbType.Bigint, seed.CompanyId);
        Add(header, "source", NpgsqlDbType.Bigint, seed.SourceShopId);
        Add(header, "destination", NpgsqlDbType.Bigint, seed.DestinationShopId);
        Add(header, "employee", NpgsqlDbType.Bigint, seed.EmployeeId);
        Add(header, "created", NpgsqlDbType.TimestampTz, DateTime.UtcNow);
        var transferId = Convert.ToInt64(await header.ExecuteScalarAsync());

        await using var line = connection.CreateCommand();
        line.Transaction = transaction.GetDbTransaction();
        line.CommandText = """
            INSERT INTO stock_transfer_line
                (transfer_id, company_id, source_shop_id, destination_shop_id,
                 product_catalog_item_id, is_quantity_tracked_product, quantity_requested)
            VALUES (@transfer, @company, @source, @destination, @product, TRUE, @quantity)
            """;
        Add(line, "transfer", NpgsqlDbType.Bigint, transferId);
        Add(line, "company", NpgsqlDbType.Bigint, seed.CompanyId);
        Add(line, "source", NpgsqlDbType.Bigint, seed.SourceShopId);
        Add(line, "destination", NpgsqlDbType.Bigint, seed.DestinationShopId);
        Add(line, "product", NpgsqlDbType.Bigint, seed.ProductId);
        Add(line, "quantity", NpgsqlDbType.Integer, quantity);
        await line.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
        return transferId;
    }

    private static async Task<int> ScalarAsync(
        PcHouseStoreDbContext context, string sql, params (string Name, object Value)[] parameters)
    {
        var connection = context.Database.GetDbConnection();
        var close = connection.State != ConnectionState.Open;
        if (close) await connection.OpenAsync();
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            foreach (var (name, value) in parameters)
                command.Parameters.Add(new NpgsqlParameter(name, value));
            return Convert.ToInt32(await command.ExecuteScalarAsync());
        }
        finally
        {
            if (close) await connection.CloseAsync();
        }
    }

    private static async Task<string> TextAsync(
        PcHouseStoreDbContext context, string sql, params (string Name, object Value)[] parameters)
    {
        var connection = context.Database.GetDbConnection();
        var close = connection.State != ConnectionState.Open;
        if (close) await connection.OpenAsync();
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            foreach (var (name, value) in parameters)
                command.Parameters.Add(new NpgsqlParameter(name, value));
            return (string)(await command.ExecuteScalarAsync())!;
        }
        finally
        {
            if (close) await connection.CloseAsync();
        }
    }

    private static void Add(DbCommand command, string name, NpgsqlDbType type, object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });

    private sealed record Seed(
        long CompanyId, long SourceShopId, long DestinationShopId, long EmployeeId, long ProductId);
}
