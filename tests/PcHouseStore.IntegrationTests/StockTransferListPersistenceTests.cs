using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;
using PcHouseStore.Application.Stock.Transfers;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;
using PcHouseStore.Infrastructure.Persistence.Repositories;

namespace PcHouseStore.IntegrationTests;

public sealed class StockTransferListPersistenceTests
{
    [PostgreSqlFact]
    public async Task ListAsync_ScopesDirectionsFiltersSearchAndPaginationToActiveShop()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_stock_transfer_list_{Guid.NewGuid():N}";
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
            var now = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);

            var outgoingRecent = await CreateTransferAsync(
                context, seed, seed.ShopAId, seed.ShopBId, now,
                [(seed.AlphaProductId, 2), (seed.BetaProductId, 3)]);
            var incoming = await CreateTransferAsync(
                context, seed, seed.ShopCId, seed.ShopAId, now.AddHours(-1),
                [(seed.AlphaProductId, 4)]);
            await CreateTransferAsync(
                context, seed, seed.ShopBId, seed.ShopCId, now.AddHours(-2),
                [(seed.BetaProductId, 5)]);
            var outgoingOlder = await CreateTransferAsync(
                context, seed, seed.ShopAId, seed.ShopCId, now.AddHours(-3),
                [(seed.BetaProductId, 1)]);

            var repository = new StockTransferListRepository(context);

            var allForA = await repository.ListAsync(
                new StockTransferListQuery(Direction: "ALL", Page: 1, PageSize: 20),
                seed.CompanyId,
                seed.ShopAId);

            Assert.Equal(3, allForA.TotalCount);
            Assert.Equal(1, allForA.TotalPages);
            Assert.Equal(
                new[] { outgoingRecent, incoming, outgoingOlder },
                allForA.Items.Select(item => item.Id).ToArray());

            var recentSummary = allForA.Items[0];
            Assert.Equal(2, recentSummary.LineCount);
            Assert.Equal(5, recentSummary.QuantityRequested);
            Assert.Equal(0, recentSummary.QuantityDispatched);
            Assert.Equal(0, recentSummary.QuantityReceived);
            Assert.Equal("Source A", recentSummary.SourceShopName);
            Assert.Equal("Destination B", recentSummary.DestinationShopName);

            var outgoing = await repository.ListAsync(
                new StockTransferListQuery(Direction: "OUTGOING"),
                seed.CompanyId,
                seed.ShopAId);
            Assert.Equal(2, outgoing.TotalCount);
            Assert.All(outgoing.Items, item => Assert.Equal(seed.ShopAId, item.SourceShopId));

            var incomingOnly = await repository.ListAsync(
                new StockTransferListQuery(Direction: "INCOMING"),
                seed.CompanyId,
                seed.ShopAId);
            var incomingItem = Assert.Single(incomingOnly.Items);
            Assert.Equal(incoming, incomingItem.Id);
            Assert.Equal(seed.ShopAId, incomingItem.DestinationShopId);

            var sameCompanyButUnrelatedShop = await repository.ListAsync(
                new StockTransferListQuery(Direction: "ALL"),
                seed.CompanyId,
                seed.ShopBId);
            Assert.Equal(2, sameCompanyButUnrelatedShop.TotalCount);
            Assert.Contains(sameCompanyButUnrelatedShop.Items, item => item.Id == outgoingRecent);
            Assert.Contains(sameCompanyButUnrelatedShop.Items, item =>
                item.SourceShopId == seed.ShopBId && item.DestinationShopId == seed.ShopCId);
            Assert.DoesNotContain(sameCompanyButUnrelatedShop.Items, item => item.Id == incoming);

            var productSearch = await repository.ListAsync(
                new StockTransferListQuery(Search: "alpha", Direction: "ALL"),
                seed.CompanyId,
                seed.ShopAId);
            Assert.Equal(2, productSearch.TotalCount);
            Assert.Contains(productSearch.Items, item => item.Id == outgoingRecent);
            Assert.Contains(productSearch.Items, item => item.Id == incoming);

            var percentSearch = await repository.ListAsync(
                new StockTransferListQuery(Search: "%", Direction: "ALL"),
                seed.CompanyId,
                seed.ShopAId);
            Assert.Empty(percentSearch.Items);
            Assert.Equal(0, percentSearch.TotalCount);

            var underscoreSearch = await repository.ListAsync(
                new StockTransferListQuery(Search: "_", Direction: "ALL"),
                seed.CompanyId,
                seed.ShopAId);
            Assert.Empty(underscoreSearch.Items);
            Assert.Equal(0, underscoreSearch.TotalCount);

            var backslashSearch = await repository.ListAsync(
                new StockTransferListQuery(Search: "\\\\", Direction: "ALL"),
                seed.CompanyId,
                seed.ShopAId);
            Assert.Empty(backslashSearch.Items);
            Assert.Equal(0, backslashSearch.TotalCount);

            var idSearch = await repository.ListAsync(
                new StockTransferListQuery(Search: outgoingOlder.ToString(), Direction: "ALL"),
                seed.CompanyId,
                seed.ShopAId);
            Assert.Equal(outgoingOlder, Assert.Single(idSearch.Items).Id);

            var dateFiltered = await repository.ListAsync(
                new StockTransferListQuery(
                    CreatedFrom: new DateTimeOffset(now.AddHours(-1), TimeSpan.Zero),
                    CreatedTo: new DateTimeOffset(now, TimeSpan.Zero),
                    Direction: "ALL"),
                seed.CompanyId,
                seed.ShopAId);
            Assert.Equal(2, dateFiltered.TotalCount);
            Assert.Contains(dateFiltered.Items, item => item.Id == outgoingRecent);
            Assert.Contains(dateFiltered.Items, item => item.Id == incoming);
            Assert.DoesNotContain(dateFiltered.Items, item => item.Id == outgoingOlder);

            var firstPage = await repository.ListAsync(
                new StockTransferListQuery(Direction: "ALL", Page: 1, PageSize: 2),
                seed.CompanyId,
                seed.ShopAId);
            var secondPage = await repository.ListAsync(
                new StockTransferListQuery(Direction: "ALL", Page: 2, PageSize: 2),
                seed.CompanyId,
                seed.ShopAId);
            Assert.Equal(3, firstPage.TotalCount);
            Assert.Equal(2, firstPage.Items.Count);
            Assert.Single(secondPage.Items);
            Assert.Equal(outgoingRecent, firstPage.Items[0].Id);
            Assert.Equal(incoming, firstPage.Items[1].Id);
            Assert.Equal(outgoingOlder, secondPage.Items[0].Id);
            Assert.Equal(2, firstPage.TotalPages);
            Assert.Equal(2, secondPage.TotalPages);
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
            Name = "Stock Transfer List Test",
            Address = "Test",
            ContactOne = "Test",
            IsActive = true
        };
        context.Companies.Add(company);
        await context.SaveChangesAsync();

        var shopA = new ShopRecord
        {
            CompanyId = company.Id,
            Code = "LIST-A",
            Name = "Source A",
            IsActive = true
        };
        var shopB = new ShopRecord
        {
            CompanyId = company.Id,
            Code = "LIST-B",
            Name = "Destination B",
            IsActive = true
        };
        var shopC = new ShopRecord
        {
            CompanyId = company.Id,
            Code = "LIST-C",
            Name = "Other C",
            IsActive = true
        };
        var employee = new EmployeeRecord
        {
            CompanyId = company.Id,
            EmployeeCode = "list-employee",
            PasswordHash = "unused",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        var category = new ProductCategoryRecord
        {
            CompanyId = company.Id,
            Name = "Transfer List Products",
            Code = "TRANSFER-LIST",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        context.AddRange(shopA, shopB, shopC, employee, category);
        await context.SaveChangesAsync();

        var alpha = QuantityProduct(company.Id, category.Id, "Alpha Widget");
        var beta = QuantityProduct(company.Id, category.Id, "Beta Widget");
        context.CatalogItems.AddRange(alpha, beta);
        await context.SaveChangesAsync();

        return new Seed(company.Id, shopA.Id, shopB.Id, shopC.Id, employee.Id, alpha.Id, beta.Id);
    }

    private static CatalogItemRecord QuantityProduct(long companyId, long categoryId, string name)
    {
        var now = DateTime.UtcNow;
        return new CatalogItemRecord
        {
            CompanyId = companyId,
            Kind = "PRODUCT",
            Name = name,
            ListPrice = 10m,
            ProductCategoryId = categoryId,
            InventoryTrackingMode = "QUANTITY",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    private static async Task<long> CreateTransferAsync(
        PcHouseStoreDbContext context,
        Seed seed,
        long sourceShopId,
        long destinationShopId,
        DateTime createdAt,
        IReadOnlyList<(long ProductId, int Quantity)> lines)
    {
        var connection = context.Database.GetDbConnection();
        await using var transaction = await context.Database.BeginTransactionAsync();

        await using var header = connection.CreateCommand();
        header.Transaction = transaction.GetDbTransaction();
        header.CommandText = """
            INSERT INTO stock_transfer
                (company_id, source_shop_id, destination_shop_id, status,
                 created_by_employee_id, created_at)
            VALUES
                (@company_id, @source_shop_id, @destination_shop_id, 'DRAFT',
                 @employee_id, @created_at)
            RETURNING id
            """;
        Add(header, "company_id", NpgsqlDbType.Bigint, seed.CompanyId);
        Add(header, "source_shop_id", NpgsqlDbType.Bigint, sourceShopId);
        Add(header, "destination_shop_id", NpgsqlDbType.Bigint, destinationShopId);
        Add(header, "employee_id", NpgsqlDbType.Bigint, seed.EmployeeId);
        Add(header, "created_at", NpgsqlDbType.TimestampTz, createdAt);
        var transferId = Convert.ToInt64(await header.ExecuteScalarAsync());

        foreach (var (productId, quantity) in lines)
        {
            await using var line = connection.CreateCommand();
            line.Transaction = transaction.GetDbTransaction();
            line.CommandText = """
                INSERT INTO stock_transfer_line
                    (transfer_id, company_id, source_shop_id, destination_shop_id,
                     product_catalog_item_id, is_quantity_tracked_product, quantity_requested)
                VALUES
                    (@transfer_id, @company_id, @source_shop_id, @destination_shop_id,
                     @product_id, TRUE, @quantity)
                """;
            Add(line, "transfer_id", NpgsqlDbType.Bigint, transferId);
            Add(line, "company_id", NpgsqlDbType.Bigint, seed.CompanyId);
            Add(line, "source_shop_id", NpgsqlDbType.Bigint, sourceShopId);
            Add(line, "destination_shop_id", NpgsqlDbType.Bigint, destinationShopId);
            Add(line, "product_id", NpgsqlDbType.Bigint, productId);
            Add(line, "quantity", NpgsqlDbType.Integer, quantity);
            await line.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
        return transferId;
    }

    private static void Add(System.Data.Common.DbCommand command, string name, NpgsqlDbType type, object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });

    private sealed record Seed(
        long CompanyId,
        long ShopAId,
        long ShopBId,
        long ShopCId,
        long EmployeeId,
        long AlphaProductId,
        long BetaProductId);
}
