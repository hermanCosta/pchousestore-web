using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;
using PcHouseStore.Application.Stock.Transfers;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;
using PcHouseStore.Infrastructure.Persistence.Repositories;

namespace PcHouseStore.IntegrationTests;

public sealed class StockTransferDetailsPersistenceTests
{
    [PostgreSqlFact]
    public async Task GetAsync_ReturnsLinesAndMovementHistoryOnlyForSourceOrDestinationShop()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_transfer_details_{Guid.NewGuid():N}";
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

            var now = DateTime.UtcNow;
            var company = new CompanyRecord
            {
                Name = "Stock Transfer Details Test",
                Address = "Test",
                ContactOne = "Test",
                IsActive = true
            };
            context.Companies.Add(company);
            await context.SaveChangesAsync();

            var source = new ShopRecord
            {
                CompanyId = company.Id, Code = "DETAIL-A", Name = "Source Shop", IsActive = true
            };
            var destination = new ShopRecord
            {
                CompanyId = company.Id, Code = "DETAIL-B", Name = "Destination Shop", IsActive = true
            };
            var unrelated = new ShopRecord
            {
                CompanyId = company.Id, Code = "DETAIL-C", Name = "Unrelated Shop", IsActive = true
            };
            var employee = new EmployeeRecord
            {
                CompanyId = company.Id, EmployeeCode = "details-employee", PasswordHash = "unused",
                IsActive = true, CreatedAt = now, UpdatedAt = now
            };
            var category = new ProductCategoryRecord
            {
                CompanyId = company.Id, Name = "Details Products", Code = "DETAILS",
                IsActive = true, CreatedAt = now, UpdatedAt = now
            };
            context.AddRange(source, destination, unrelated, employee, category);
            await context.SaveChangesAsync();

            var product = new CatalogItemRecord
            {
                CompanyId = company.Id, Kind = "PRODUCT", Name = "Details Widget", Sku = "SKU-DTL00001",
                ListPrice = 12m, ProductCategoryId = category.Id, InventoryTrackingMode = "QUANTITY",
                IsActive = true, CreatedAt = now, UpdatedAt = now
            };
            context.CatalogItems.Add(product);
            await context.SaveChangesAsync();

            await using var transaction = await context.Database.BeginTransactionAsync();
            var db = context.Database.GetDbConnection();
            await using var header = db.CreateCommand();
            header.Transaction = transaction.GetDbTransaction();
            header.CommandText = """
                INSERT INTO stock_transfer
                    (company_id, source_shop_id, destination_shop_id, status, created_by_employee_id, created_at)
                VALUES (@company, @source, @destination, 'DRAFT', @employee, @created)
                RETURNING id
                """;
            Add(header, "company", NpgsqlDbType.Bigint, company.Id);
            Add(header, "source", NpgsqlDbType.Bigint, source.Id);
            Add(header, "destination", NpgsqlDbType.Bigint, destination.Id);
            Add(header, "employee", NpgsqlDbType.Bigint, employee.Id);
            Add(header, "created", NpgsqlDbType.TimestampTz, now);
            var transferId = Convert.ToInt64(await header.ExecuteScalarAsync());

            await using var line = db.CreateCommand();
            line.Transaction = transaction.GetDbTransaction();
            line.CommandText = """
                INSERT INTO stock_transfer_line
                    (transfer_id, company_id, source_shop_id, destination_shop_id,
                     product_catalog_item_id, is_quantity_tracked_product, quantity_requested)
                VALUES (@transfer, @company, @source, @destination, @product, TRUE, 5)
                RETURNING id
                """;
            Add(line, "transfer", NpgsqlDbType.Bigint, transferId);
            Add(line, "company", NpgsqlDbType.Bigint, company.Id);
            Add(line, "source", NpgsqlDbType.Bigint, source.Id);
            Add(line, "destination", NpgsqlDbType.Bigint, destination.Id);
            Add(line, "product", NpgsqlDbType.Bigint, product.Id);
            var lineId = Convert.ToInt64(await line.ExecuteScalarAsync());
            await transaction.CommitAsync();

            var repository = new StockTransferDetailsRepository(context);
            var fromSource = await repository.GetAsync(company.Id, source.Id, transferId);
            Assert.NotNull(fromSource);
            Assert.Equal("DRAFT", fromSource.Status);
            Assert.Equal("Source Shop", fromSource.SourceShopName);
            Assert.Equal("Destination Shop", fromSource.DestinationShopName);
            var detailLine = Assert.Single(fromSource.Lines);
            Assert.Equal(lineId, detailLine.Id);
            Assert.Equal(product.Id, detailLine.ProductCatalogItemId);
            Assert.Equal("Details Widget", detailLine.ProductName);
            Assert.Equal("SKU-DTL00001", detailLine.Sku);
            Assert.Equal(5, detailLine.QuantityRequested);
            Assert.Equal(0, detailLine.QuantityDispatched);
            Assert.Equal(0, detailLine.QuantityReceived);
            Assert.Equal(0, detailLine.QuantityOutstanding);
            Assert.Empty(detailLine.Movements);

            var fromDestination = await repository.GetAsync(company.Id, destination.Id, transferId);
            Assert.NotNull(fromDestination);
            Assert.Equal(transferId, fromDestination.Id);

            var fromUnrelated = await repository.GetAsync(company.Id, unrelated.Id, transferId);
            Assert.Null(fromUnrelated);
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

    private static void Add(System.Data.Common.DbCommand command, string name, NpgsqlDbType type, object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });
}
