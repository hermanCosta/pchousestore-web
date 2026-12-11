using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;
using PcHouseStore.Infrastructure.Persistence.Queries;
using PcHouseStore.Infrastructure.Persistence.Repositories;

namespace PcHouseStore.IntegrationTests;

public sealed class ServiceOrderHistoryRepositoryTests
{
    [Fact]
    public async Task RepositoryRejectsMalformedCursorAndInvalidFiltersBeforeDatabaseAccess()
    {
        var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=not_used;Username=test;Password=test;Timeout=1")
            .Options;
        await using var context = new PcHouseStoreDbContext(options);
        var repository = new ServiceOrderHistoryRepository(
            context,
            new ServiceOrderHistoryCursor(new EphemeralDataProtectionProvider()));

        await Assert.ThrowsAsync<InvalidServiceOrderHistoryCursorException>(() =>
            repository.GetPageAsync(1, 1, 1, cursor: "tampered-cursor"));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            repository.GetPageAsync(1, 1, 1, new ServiceOrderHistoryQueryFilter(
                FromDate: new DateOnly(2026, 3, 30),
                ToDate: new DateOnly(2026, 3, 29))));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            repository.GetPageAsync(1, 1, 1, new ServiceOrderHistoryQueryFilter(EmployeeId: 0)));
    }

    [PostgreSqlFact]
    public async Task HistoryRepository_PaginatesFiltersPreservesCorrectionContextAndBindsCursor()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING");
        Assert.False(string.IsNullOrWhiteSpace(baseConnectionString));
        var schema = $"pc_house_store_history_query_{Guid.NewGuid():N}";

        await using (var adminConnection = new NpgsqlConnection(baseConnectionString))
        {
            await adminConnection.OpenAsync();
            await using var createSchema = adminConnection.CreateCommand();
            createSchema.CommandText = $"CREATE SCHEMA \"{schema}\"";
            await createSchema.ExecuteNonQueryAsync();
        }

        try
        {
            var scopedConnection = new NpgsqlConnectionStringBuilder(baseConnectionString)
            {
                SearchPath = schema
            }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>()
                .UseNpgsql(scopedConnection)
                .Options;

            await using var context = new PcHouseStoreDbContext(options);
            await context.Database.MigrateAsync("20261208015751_AddServiceOrderHistoryPaymentSourceIndex");
            var fixture = await SeedAsync(context);
            await context.Database.MigrateAsync();
            await AssertNewCorrectionIsBlockedAsync(context, fixture.ServiceOrderId, fixture.CompanyId, fixture.SecondShopId, fixture.SecondEmployeeId,
                fixture.RootIds[0]);
            var dataProtectionProvider = new EphemeralDataProtectionProvider();
            var repository = new ServiceOrderHistoryRepository(
                context,
                new ServiceOrderHistoryCursor(dataProtectionProvider));

            await Assert.ThrowsAsync<PcHouseStore.Application.ServiceOrders.History.ServiceOrderHistoryNotFoundException>(() =>
                repository.GetPageAsync(fixture.ServiceOrderId, fixture.CompanyId, fixture.SecondShopId));
            await Assert.ThrowsAsync<PcHouseStore.Application.ServiceOrders.History.ServiceOrderHistoryNotFoundException>(() =>
                repository.GetPageAsync(fixture.ServiceOrderId, fixture.CompanyId + 1, fixture.PrimaryShopId));
            await Assert.ThrowsAsync<PcHouseStore.Application.ServiceOrders.History.ServiceOrderHistoryNotFoundException>(() =>
                repository.GetPageAsync(fixture.ServiceOrderId + 1, fixture.CompanyId, fixture.PrimaryShopId));
            await AddReceivedTransferEvidenceAsync(context, fixture);
            var transferredShopPage = await repository.GetPageAsync(
                fixture.ServiceOrderId, fixture.CompanyId, fixture.SecondShopId);
            Assert.NotEmpty(transferredShopPage.Items);

            var firstPage = await repository.GetPageAsync(fixture.ServiceOrderId, fixture.CompanyId, fixture.PrimaryShopId);
            Assert.Equal(50, firstPage.Items.Count);
            Assert.NotNull(firstPage.NextCursor);
            Assert.Equal(fixture.RootIdsDescending.Take(50), firstPage.Items.Select(entry => entry.Id));
            Assert.Equal(fixture.RootIds.OrderByDescending(id => id).Take(47),
                firstPage.Items.Skip(3).Select(entry => entry.Id));

            var nextPage = await repository.GetPageAsync(
                fixture.ServiceOrderId,
                fixture.CompanyId,
                fixture.PrimaryShopId,
                cursor: firstPage.NextCursor);
            Assert.Equal(fixture.RootIdsDescending.Skip(50), nextPage.Items.Select(entry => entry.Id));
            Assert.Equal(4, nextPage.Items.Count);
            Assert.True(CountEntries(nextPage.Items) > nextPage.Items.Count);
            var allPages = firstPage.Items.Concat(nextPage.Items).Select(entry => entry.Id).ToArray();
            Assert.Equal(fixture.RootIdsDescending, allPages);
            Assert.Equal(allPages.Length, allPages.Distinct().Count());

            var filtered = await repository.GetPageAsync(
                fixture.ServiceOrderId,
                fixture.CompanyId,
                fixture.PrimaryShopId,
                new ServiceOrderHistoryQueryFilter(EntryTypes: [" target ", "CORRECTION_MATCH"]));
            Assert.Equal(fixture.RootIds.Take(2).Reverse(), filtered.Items.Select(entry => entry.Id));
            Assert.False(filtered.Items[0].IsContextOnly);
            Assert.True(Assert.Single(filtered.Items[0].Corrections).IsContextOnly);
            Assert.True(filtered.Items[1].IsContextOnly);
            var matchedCorrection = Assert.Single(filtered.Items[1].Corrections, correction =>
                correction.EntryType == "CORRECTION_MATCH");
            Assert.False(matchedCorrection.IsContextOnly);
            Assert.True(Assert.Single(matchedCorrection.Corrections).IsContextOnly);
            Assert.Contains(filtered.Items[1].Corrections, correction => correction.IsContextOnly);

            var employeeFiltered = await repository.GetPageAsync(
                fixture.ServiceOrderId,
                fixture.CompanyId,
                fixture.PrimaryShopId,
                new ServiceOrderHistoryQueryFilter(EmployeeId: fixture.SecondEmployeeId));
            Assert.Equal(fixture.RootIds[0], Assert.Single(employeeFiltered.Items).Id);

            var shopFiltered = await repository.GetPageAsync(
                fixture.ServiceOrderId,
                fixture.CompanyId,
                fixture.PrimaryShopId,
                new ServiceOrderHistoryQueryFilter(ShopId: fixture.SecondShopId));
            Assert.Equal("Los Angeles Shop", Assert.Single(shopFiltered.Items).ShopName);

            var combinedFiltered = await repository.GetPageAsync(
                fixture.ServiceOrderId,
                fixture.CompanyId,
                fixture.PrimaryShopId,
                new ServiceOrderHistoryQueryFilter(
                    EntryTypes: ["CORRECTION_MATCH"],
                    EmployeeId: fixture.SecondEmployeeId));
            Assert.Equal(fixture.RootIds[0], Assert.Single(combinedFiltered.Items).Id);

            var dateFiltered = await repository.GetPageAsync(
                fixture.ServiceOrderId,
                fixture.CompanyId,
                fixture.PrimaryShopId,
                new ServiceOrderHistoryQueryFilter(
                    FromDate: new DateOnly(2026, 3, 29),
                    ToDate: new DateOnly(2026, 3, 29)));
            Assert.Equal(fixture.DateBoundaryRootIds, dateFiltered.Items.Select(entry => entry.Id));

            await Assert.ThrowsAsync<InvalidServiceOrderHistoryCursorException>(() =>
                repository.GetPageAsync(fixture.ServiceOrderId, fixture.CompanyId, fixture.PrimaryShopId,
                    cursor: (firstPage.NextCursor![0] == 'A' ? "B" : "A") + firstPage.NextCursor[1..]));
            var legacyProtectedBytes = dataProtectionProvider
                .CreateProtector("PcHouseStore.ServiceOrderHistory.KeysetCursor.v1")
                .Protect(System.Text.Encoding.UTF8.GetBytes("{}"));
            var legacyCursor = Convert.ToBase64String(legacyProtectedBytes)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');
            await Assert.ThrowsAsync<InvalidServiceOrderHistoryCursorException>(() =>
                repository.GetPageAsync(fixture.ServiceOrderId, fixture.CompanyId, fixture.PrimaryShopId,
                    cursor: legacyCursor));
            await Assert.ThrowsAsync<InvalidServiceOrderHistoryCursorException>(() =>
                repository.GetPageAsync(fixture.ServiceOrderId, fixture.CompanyId, fixture.PrimaryShopId,
                    new ServiceOrderHistoryQueryFilter(EmployeeId: fixture.SecondEmployeeId), firstPage.NextCursor));
            await Assert.ThrowsAsync<InvalidServiceOrderHistoryCursorException>(() =>
                repository.GetPageAsync(fixture.ServiceOrderId + 1, fixture.CompanyId, fixture.PrimaryShopId, cursor: firstPage.NextCursor));
            await Assert.ThrowsAsync<InvalidServiceOrderHistoryCursorException>(() =>
                repository.GetPageAsync(fixture.ServiceOrderId, fixture.CompanyId + 1, fixture.PrimaryShopId, cursor: firstPage.NextCursor));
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

    private static async Task<RepositoryFixture> SeedAsync(PcHouseStoreDbContext context)
    {
        var company = new CompanyRecord
        {
            Name = "History Query Test Company",
            Address = "Test address",
            ContactOne = "Test contact",
            IsActive = true
        };
        context.Companies.Add(company);
        await context.SaveChangesAsync();

        var primaryShop = new ShopRecord
        {
            CompanyId = company.Id,
            Code = "HISTORY-ONE",
            Name = "Dublin Shop",
            TimeZone = "Europe/Dublin",
            IsActive = true
        };
        var secondaryShop = new ShopRecord
        {
            CompanyId = company.Id,
            Code = "HISTORY-TWO",
            Name = "Los Angeles Shop",
            TimeZone = "America/Los_Angeles",
            IsActive = true
        };
        context.Shops.AddRange(primaryShop, secondaryShop);

        var person = new PersonRecord
        {
            CompanyId = company.Id,
            FirstName = "Test",
            LastName = "Customer",
            ContactNo = "+353000000000"
        };
        context.People.Add(person);
        var employee = new EmployeeRecord
        {
            CompanyId = company.Id,
            EmployeeCode = "history-query-one",
            PasswordHash = "not-used-in-tests",
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        var secondEmployee = new EmployeeRecord
        {
            CompanyId = company.Id,
            EmployeeCode = "history-query-two",
            PasswordHash = "not-used-in-tests",
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        context.Employees.AddRange(employee, secondEmployee);
        await context.SaveChangesAsync();

        var customer = new CustomerRecord
        {
            CompanyId = company.Id,
            PersonId = person.Id,
            PhoneE164 = "+35312345678",
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        var device = new DeviceRecord
        {
            CompanyId = company.Id,
            Brand = "Test",
            Model = "Device",
            SerialNumber = "history-query-device",
            IsActive = true
        };
        context.Customers.Add(customer);
        context.Devices.Add(device);
        await context.SaveChangesAsync();

        var serviceOrder = new ServiceOrderRecord
        {
            CompanyId = company.Id,
            OriginShopId = primaryShop.Id,
            ShopId = primaryShop.Id,
            DisplayNumber = 1,
            CustomerId = customer.Id,
            DeviceId = device.Id,
            CreatedByEmployeeId = employee.Id,
            CreatedAt = DateTime.UtcNow,
            Status = "CREATED",
            CurrencyCode = "EUR"
        };
        context.ServiceOrders.Add(serviceOrder);
        await context.SaveChangesAsync();

        var baseCreatedAt = new DateTime(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var roots = Enumerable.Range(1, 51)
            .Select(index => new ServiceOrderHistoryRecord
            {
                CompanyId = company.Id,
                ServiceOrderId = serviceOrder.Id,
                ShopId = primaryShop.Id,
                EmployeeId = employee.Id,
                EmployeeNameSnapshot = "First Employee",
                EntryType = index == 2 ? "TARGET" : "ROOT",
                Description = $"Root {index}",
                CreatedAt = baseCreatedAt
            })
            .ToList();
        context.ServiceOrderHistory.AddRange(roots);
        await context.SaveChangesAsync();

        var firstCorrection = new ServiceOrderHistoryRecord
        {
            CompanyId = company.Id,
            ServiceOrderId = serviceOrder.Id,
            ShopId = primaryShop.Id,
            EmployeeId = secondEmployee.Id,
            EmployeeNameSnapshot = "Second Employee",
            EntryType = "CORRECTION_MATCH",
            Description = "Correction of first root",
            CorrectsHistoryEntryId = roots[0].Id,
            CreatedAt = baseCreatedAt.AddMinutes(1)
        };
        context.ServiceOrderHistory.Add(firstCorrection);
        await context.SaveChangesAsync();
        context.ServiceOrderHistory.AddRange(
            new ServiceOrderHistoryRecord
            {
                CompanyId = company.Id,
                ServiceOrderId = serviceOrder.Id,
                ShopId = primaryShop.Id,
                EmployeeId = employee.Id,
                EmployeeNameSnapshot = "First Employee",
                EntryType = "CORRECTION_OTHER",
                Description = "Another correction of the first root",
                CorrectsHistoryEntryId = roots[0].Id,
                CreatedAt = baseCreatedAt.AddMinutes(1).AddSeconds(30)
            },
            new ServiceOrderHistoryRecord
            {
                CompanyId = company.Id,
                ServiceOrderId = serviceOrder.Id,
                ShopId = primaryShop.Id,
                EmployeeId = employee.Id,
                EmployeeNameSnapshot = "First Employee",
                EntryType = "FOLLOW_UP",
                Description = "Correction of correction",
                CorrectsHistoryEntryId = firstCorrection.Id,
                CreatedAt = baseCreatedAt.AddMinutes(2)
            },
            new ServiceOrderHistoryRecord
            {
                CompanyId = company.Id,
                ServiceOrderId = serviceOrder.Id,
                ShopId = primaryShop.Id,
                EmployeeId = employee.Id,
                EmployeeNameSnapshot = "First Employee",
                EntryType = "TARGET_CHILD",
                Description = "Correction of matching root",
                CorrectsHistoryEntryId = roots[1].Id,
                CreatedAt = baseCreatedAt.AddMinutes(3)
            },
            new ServiceOrderHistoryRecord
            {
                CompanyId = company.Id,
                ServiceOrderId = serviceOrder.Id,
                ShopId = primaryShop.Id,
                EmployeeId = employee.Id,
                EmployeeNameSnapshot = "First Employee",
                EntryType = "DATE_BOUNDARY",
                Description = "Dublin local March 29",
                CreatedAt = new DateTime(2026, 3, 29, 0, 30, 0, DateTimeKind.Utc)
            },
            new ServiceOrderHistoryRecord
            {
                CompanyId = company.Id,
                ServiceOrderId = serviceOrder.Id,
                ShopId = primaryShop.Id,
                EmployeeId = employee.Id,
                EmployeeNameSnapshot = "First Employee",
                EntryType = "DATE_BOUNDARY",
                Description = "Dublin local March 30",
                CreatedAt = new DateTime(2026, 3, 29, 23, 30, 0, DateTimeKind.Utc)
            },
            new ServiceOrderHistoryRecord
            {
                CompanyId = company.Id,
                ServiceOrderId = serviceOrder.Id,
                ShopId = secondaryShop.Id,
                EmployeeId = employee.Id,
                EmployeeNameSnapshot = "First Employee",
                EntryType = "DATE_BOUNDARY",
                Description = "Los Angeles local March 29",
                CreatedAt = new DateTime(2026, 3, 29, 7, 30, 0, DateTimeKind.Utc)
            });
        await context.SaveChangesAsync();

        var boundaryRoots = await context.ServiceOrderHistory.AsNoTracking()
            .Where(entry => entry.ServiceOrderId == serviceOrder.Id && entry.EntryType == "DATE_BOUNDARY")
            .OrderByDescending(entry => entry.CreatedAt)
            .ThenByDescending(entry => entry.Id)
            .Select(entry => new { entry.Id, entry.Description })
            .ToListAsync();

        var rootsDescending = await context.ServiceOrderHistory.AsNoTracking()
            .Where(entry => entry.ServiceOrderId == serviceOrder.Id && entry.CorrectsHistoryEntryId == null)
            .OrderByDescending(entry => entry.CreatedAt)
            .ThenByDescending(entry => entry.Id)
            .Select(entry => entry.Id)
            .ToArrayAsync();

        return new RepositoryFixture(
            company.Id,
            serviceOrder.Id,
            secondEmployee.Id,
            secondaryShop.Id,
            primaryShop.Id,
            roots.Select(root => root.Id).ToArray(),
            rootsDescending,
            boundaryRoots.Where(root => root.Description != "Dublin local March 30").Select(root => root.Id).ToArray());
    }

    private static async Task AddReceivedTransferEvidenceAsync(PcHouseStoreDbContext context, RepositoryFixture fixture)
    {
        var order = await context.ServiceOrders.SingleAsync(item => item.Id == fixture.ServiceOrderId);
        var transfer = new ServiceOrderTransferRecord
        {
            CompanyId = fixture.CompanyId,
            ServiceOrderId = fixture.ServiceOrderId,
            SourceShopId = fixture.PrimaryShopId,
            DestinationShopId = fixture.SecondShopId,
            Status = "RETURNED_TO_SOURCE",
            CreatedByEmployeeId = order.CreatedByEmployeeId,
            CreatedAt = DateTime.UtcNow
        };
        context.ServiceOrderTransfers.Add(transfer);
        await context.SaveChangesAsync();

        var financialEvent = new ServiceOrderTransferFinancialEventRecord
        {
            CompanyId = fixture.CompanyId,
            ServiceOrderTransferId = transfer.Id,
            ServiceOrderId = fixture.ServiceOrderId,
            SourceShopId = fixture.PrimaryShopId,
            DestinationShopId = fixture.SecondShopId,
            EmployeeId = order.CreatedByEmployeeId,
            EmployeeNameSnapshot = "First Employee",
            OccurredAt = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow,
            CurrencyCode = "EUR"
        };
        context.ServiceOrderTransferFinancialEvents.Add(financialEvent);
        await context.SaveChangesAsync();
        context.ServiceOrderTransferEvents.Add(new ServiceOrderTransferEventRecord
        {
            CompanyId = fixture.CompanyId,
            ServiceOrderTransferId = transfer.Id,
            ServiceOrderId = fixture.ServiceOrderId,
            SourceShopId = fixture.PrimaryShopId,
            DestinationShopId = fixture.SecondShopId,
            ActorShopId = fixture.SecondShopId,
            EventType = "TRANSFER_RECEIVED",
            EmployeeId = order.CreatedByEmployeeId,
            EmployeeNameSnapshot = "First Employee",
            FinancialEventId = financialEvent.Id,
            OccurredAt = DateTime.UtcNow
        });
        await context.SaveChangesAsync();
    }

    private static async Task AssertNewCorrectionIsBlockedAsync(
        PcHouseStoreDbContext context,
        long serviceOrderId,
        long companyId,
        long shopId,
        long employeeId,
        long parentHistoryId)
    {
        var exception = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await context.Database.OpenConnectionAsync();
            await using var command = context.Database.GetDbConnection().CreateCommand();
            command.CommandText = """
                INSERT INTO service_order_history
                    (company_id, service_order_id, shop_id, employee_id, employee_name_snapshot,
                     entry_type, description, corrects_history_entry_id, created_at)
                VALUES (@company, @order, @shop, @employee, 'Test Employee',
                        'MANUAL_NOTE', 'correction is disabled', @parent, now())
                """;
            command.Parameters.Add(new NpgsqlParameter("company", companyId));
            command.Parameters.Add(new NpgsqlParameter("order", serviceOrderId));
            command.Parameters.Add(new NpgsqlParameter("shop", shopId));
            command.Parameters.Add(new NpgsqlParameter("employee", employeeId));
            command.Parameters.Add(new NpgsqlParameter("parent", parentHistoryId));
            await command.ExecuteNonQueryAsync();
        });

        Assert.Equal("55000", exception.SqlState);
        Assert.Contains("corrections are disabled", exception.MessageText, StringComparison.OrdinalIgnoreCase);
    }

    private static int CountEntries(IEnumerable<ServiceOrderHistoryEntry> roots) =>
        roots.Sum(entry => 1 + CountEntries(entry.Corrections));

    private sealed record RepositoryFixture(
        long CompanyId,
        long ServiceOrderId,
        long SecondEmployeeId,
        long SecondShopId,
        long PrimaryShopId,
        long[] RootIds,
        long[] RootIdsDescending,
        long[] DateBoundaryRootIds);
}
