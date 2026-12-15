using Microsoft.EntityFrameworkCore;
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
}
