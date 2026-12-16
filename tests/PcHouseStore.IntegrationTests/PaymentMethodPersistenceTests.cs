using Microsoft.EntityFrameworkCore;
using Npgsql;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.IntegrationTests;

public sealed class PaymentMethodPersistenceTests
{
    [Fact]
    public void Model_MapsGlobalTenderCatalogueAndShopScopedEnablement()
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=localhost;Database=pchousestore_model_test;Username=test;Password=test")
            .Options;

        using var context = new PcHouseStoreDbContext(options);
        var method = context.Model.FindEntityType(typeof(PaymentMethodRecord));
        var shopMethod = context.Model.FindEntityType(typeof(ShopPaymentMethodRecord));

        Assert.NotNull(method);
        Assert.NotNull(shopMethod);
        Assert.Equal("payment_method", method!.GetTableName());
        Assert.Equal("shop_payment_method", shopMethod!.GetTableName());
        Assert.Equal("character varying(16)", method.FindProperty(nameof(PaymentMethodRecord.Code))!.GetColumnType());
        Assert.Equal("character varying(200)", shopMethod.FindProperty(nameof(ShopPaymentMethodRecord.ProviderConfigRef))!.GetColumnType());

        Assert.Contains(method.GetIndexes(), index =>
            index.IsUnique &&
            index.Properties.Select(property => property.Name).SequenceEqual([nameof(PaymentMethodRecord.Code)]));

        Assert.Contains(shopMethod.GetIndexes(), index =>
            index.IsUnique &&
            index.Properties.Select(property => property.Name).SequenceEqual(
                [nameof(ShopPaymentMethodRecord.ShopId), nameof(ShopPaymentMethodRecord.PaymentMethodId)]));

        Assert.Contains(shopMethod.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(ShopRecord) &&
            foreignKey.Properties.Select(property => property.Name).SequenceEqual([nameof(ShopPaymentMethodRecord.ShopId)]) &&
            foreignKey.DeleteBehavior == DeleteBehavior.Restrict);

        Assert.Contains(shopMethod.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(PaymentMethodRecord) &&
            foreignKey.Properties.Select(property => property.Name).SequenceEqual([nameof(ShopPaymentMethodRecord.PaymentMethodId)]) &&
            foreignKey.DeleteBehavior == DeleteBehavior.Restrict);
    }

    [PostgreSqlFact]
    public async Task Migration_SeedsOnlyCashAndCardAndLeavesShopEnablementExplicit()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_payment_methods_{Guid.NewGuid():N}";
        await CreateSchemaAsync(baseConnectionString, schema);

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

            var methods = await context.PaymentMethods
                .OrderBy(x => x.Code)
                .ToListAsync();

            Assert.Collection(
                methods,
                card =>
                {
                    Assert.Equal("CARD", card.Code);
                    Assert.Equal("CARD", card.Family);
                    Assert.True(card.RequiresReference);
                    Assert.False(card.AffectsDrawer);
                    Assert.True(card.IsActive);
                },
                cash =>
                {
                    Assert.Equal("CASH", cash.Code);
                    Assert.Equal("CASH", cash.Family);
                    Assert.False(cash.RequiresReference);
                    Assert.True(cash.AffectsDrawer);
                    Assert.True(cash.IsActive);
                });

            Assert.Empty(await context.ShopPaymentMethods.ToListAsync());
        }
        finally
        {
            await DropSchemaAsync(baseConnectionString, schema);
        }
    }

    private static async Task CreateSchemaAsync(string connectionString, string schema)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE SCHEMA \"{schema}\"";
        await command.ExecuteNonQueryAsync();
    }

    private static async Task DropSchemaAsync(string connectionString, string schema)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE";
        await command.ExecuteNonQueryAsync();
    }
}
