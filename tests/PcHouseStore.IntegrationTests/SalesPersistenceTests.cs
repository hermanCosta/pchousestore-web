using Microsoft.EntityFrameworkCore;
using Npgsql;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.IntegrationTests;

public sealed class SalesPersistenceTests
{
    [Fact]
    public void Model_MapsCompanyScopedSaleItemsAndImmutableSaleEvents()
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=localhost;Database=pchousestore_model_test;Username=test;Password=test")
            .Options;

        using var context = new PcHouseStoreDbContext(options);
        var sale = context.Model.FindEntityType(typeof(SaleRecord));
        var item = context.Model.FindEntityType(typeof(SaleItemRecord));
        var saleEvent = context.Model.FindEntityType(typeof(SaleEventRecord));

        Assert.NotNull(sale);
        Assert.NotNull(item);
        Assert.NotNull(saleEvent);
        Assert.Equal("sale", sale!.GetTableName());
        Assert.Equal("sale_item", item!.GetTableName());
        Assert.Equal("sale_event", saleEvent!.GetTableName());
        Assert.Equal("numeric(19,2)", sale.FindProperty(nameof(SaleRecord.Total))!.GetColumnType());
        Assert.Equal("numeric(19,2)", item.FindProperty(nameof(SaleItemRecord.UnitPrice))!.GetColumnType());
        Assert.Equal("numeric(19,2)", item.FindProperty(nameof(SaleItemRecord.LineTotal))!.GetColumnType());
        Assert.Equal("jsonb", saleEvent.FindProperty(nameof(SaleEventRecord.PayloadJson))!.GetColumnType());

        Assert.Contains(sale.GetKeys(), key =>
            key.Properties.Select(property => property.Name).SequenceEqual(
                [nameof(SaleRecord.Id), nameof(SaleRecord.ShopId), nameof(SaleRecord.CompanyId)]));

        Assert.Contains(item.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(CatalogItemRecord) &&
            foreignKey.Properties.Select(property => property.Name).SequenceEqual(
                [nameof(SaleItemRecord.CatalogItemId), nameof(SaleItemRecord.CompanyId)]));

        Assert.Contains(saleEvent.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(SaleRecord) &&
            foreignKey.Properties.Select(property => property.Name).SequenceEqual(
                [nameof(SaleEventRecord.SaleId), nameof(SaleEventRecord.ShopId), nameof(SaleEventRecord.CompanyId)]));

        Assert.Contains(saleEvent.GetIndexes(), index =>
            index.Properties.Select(property => property.Name).SequenceEqual(
                [nameof(SaleEventRecord.SaleId), nameof(SaleEventRecord.ShopId), nameof(SaleEventRecord.CompanyId),
                 nameof(SaleEventRecord.OccurredAt), nameof(SaleEventRecord.Id)]));

        Assert.True(saleEvent.GetForeignKeys().All(foreignKey => foreignKey.DeleteBehavior == DeleteBehavior.Restrict));
    }
    [PostgreSqlFact]
    public async Task Migration_CreatesSaleAggregateItemsAndAppendOnlyEventTables()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_sales_{Guid.NewGuid():N}";
        await using (var connection = new NpgsqlConnection(baseConnectionString))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"CREATE SCHEMA \"{schema}\"";
            await command.ExecuteNonQueryAsync();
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

            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT COUNT(*)
                FROM information_schema.tables
                WHERE table_schema = current_schema()
                  AND table_name IN ('sale', 'sale_item', 'sale_event')
                """;

            Assert.Equal(3L, (long)(await command.ExecuteScalarAsync())!);
        }
        finally
        {
            await using var connection = new NpgsqlConnection(baseConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE";
            await command.ExecuteNonQueryAsync();
        }
    }

}
