using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;
using PcHouseStore.Application.ServiceOrders.Listing;
using PcHouseStore.Application.ServiceOrders.History;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;
using PcHouseStore.Infrastructure.Persistence.Queries;
using PcHouseStore.Infrastructure.Persistence.Repositories;

namespace PcHouseStore.IntegrationTests;

public sealed class ServiceOrderListRepositoryTests
{
    [PostgreSqlFact]
    public async Task ListAsync_OrdersAndProjectsRowsWithoutClientSideEvaluation()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING")!;
        var schema = $"pc_house_store_order_list_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(baseConnectionString))
        {
            await admin.OpenAsync();
            await using var create = admin.CreateCommand();
            create.CommandText = $"CREATE SCHEMA \"{schema}\"";
            await create.ExecuteNonQueryAsync();
        }

        try
        {
            var connection = new NpgsqlConnectionStringBuilder(baseConnectionString)
            {
                SearchPath = schema
            }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
                .UseNpgsql(connection)
                .Options;
            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync();

            var seed = await SeedAsync(context);
            var session = new TestShopSession(seed.CompanyId, seed.ShopId);
            var history = new ServiceOrderHistoryRepository(
                context,
                new ServiceOrderHistoryCursor(new EphemeralDataProtectionProvider()));
            var creation = new ServiceOrderCreationRepository(
                context,
                history,
                session,
                TimeProvider.System);
            var actor = new ValidatedEmployee(seed.EmployeeId, "List Test Employee", "EMPLOYEE");

            var command = new CreateServiceOrderCommand(
                seed.CustomerId,
                seed.DeviceId,
                null,
                [seed.FaultId],
                [new ServiceOrderCreationLine(seed.CatalogItemId, 1)],
                null,
                null,
                null,
                Guid.NewGuid());
            await creation.CreateAsync(command, actor);
            await creation.CreateAsync(command with { IdempotencyKey = Guid.NewGuid() }, actor);

            var repository = new ServiceOrderListRepository(context);

            var newestFirst = await repository.ListAsync(
                seed.CompanyId,
                seed.ShopId,
                new ServiceOrderListQuery(SortBy: "createdAt", SortDirection: "desc"));
            Assert.Equal(2, newestFirst.TotalItems);
            Assert.Equal(2, newestFirst.Items.Count);
            Assert.Equal(2, newestFirst.Items[0].DisplayNumber);
            Assert.Equal("Test Customer", newestFirst.Items[0].Customer.Name);
            Assert.Equal("Test Laptop", newestFirst.Items[0].Device.Brand + " " + newestFirst.Items[0].Device.Model);

            var displayNumberAscending = await repository.ListAsync(
                seed.CompanyId,
                seed.ShopId,
                new ServiceOrderListQuery(SortBy: "displayNumber", SortDirection: "asc"));
            Assert.Equal([1L, 2L], displayNumberAscending.Items.Select(item => item.DisplayNumber).ToArray());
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
            Name = "Service Order List Test",
            Address = "Test",
            ContactOne = "Test",
            IsActive = true
        };
        context.Companies.Add(company);
        await context.SaveChangesAsync();

        var shop = new ShopRecord
        {
            CompanyId = company.Id,
            Code = "LIST",
            Name = "List Shop",
            TimeZone = "Europe/Dublin",
            IsActive = true
        };
        var person = new PersonRecord
        {
            CompanyId = company.Id,
            FirstName = "Test",
            LastName = "Customer",
            ContactNo = "+353000000091"
        };
        var employee = new EmployeeRecord
        {
            CompanyId = company.Id,
            EmployeeCode = "list001",
            PasswordHash = "unused",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        context.AddRange(shop, person, employee);
        await context.SaveChangesAsync();

        var customer = new CustomerRecord
        {
            CompanyId = company.Id,
            PersonId = person.Id,
            PhoneE164 = "+353000000091",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        var device = new DeviceRecord
        {
            CompanyId = company.Id,
            Brand = "Test",
            Model = "Laptop",
            SerialNumber = "LIST-DEVICE",
            IsActive = true
        };
        var fault = new FaultRecord
        {
            CompanyId = company.Id,
            SequenceNumber = 1,
            Code = "LIST",
            Description = "Test fault",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        var service = new CatalogItemRecord
        {
            CompanyId = company.Id,
            Kind = "SERVICE",
            Name = "Repair",
            ListPrice = 50m,
            ServiceDescription = "Repair service",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        context.AddRange(customer, device, fault, service);
        await context.SaveChangesAsync();

        return new Seed(company.Id, shop.Id, customer.Id, device.Id, fault.Id, service.Id, employee.Id);
    }

    private sealed record Seed(
        long CompanyId,
        long ShopId,
        long CustomerId,
        long DeviceId,
        long FaultId,
        long CatalogItemId,
        long EmployeeId);

    private sealed class TestShopSession(long companyId, long shopId) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }
}
