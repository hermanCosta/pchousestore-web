using System.Data;
using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.ServiceOrders.Listing;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class ServiceOrderListRepository(PcHouseStoreDbContext dbContext) : IServiceOrderListRepository
{
    public async Task<ServiceOrderListResponseDto> ListAsync(
        long companyId,
        long shopId,
        ServiceOrderListQuery query,
        CancellationToken cancellationToken = default)
    {
        if (companyId <= 0) throw new ArgumentOutOfRangeException(nameof(companyId));
        if (shopId <= 0) throw new ArgumentOutOfRangeException(nameof(shopId));

        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead, cancellationToken);

        var rows =
            from order in dbContext.ServiceOrders.AsNoTracking()
            join customer in dbContext.Customers.AsNoTracking()
                on new { order.CustomerId, order.CompanyId } equals new { CustomerId = customer.Id, customer.CompanyId }
            join person in dbContext.People.AsNoTracking()
                on new { customer.PersonId, customer.CompanyId } equals new { PersonId = person.Id, person.CompanyId }
            join device in dbContext.Devices.AsNoTracking()
                on new { order.DeviceId, order.CompanyId } equals new { DeviceId = device.Id, device.CompanyId }
            where order.CompanyId == companyId && order.ShopId == shopId
            select new { Order = order, Customer = customer, Person = person, Device = device };

        if (query.Statuses is { Count: > 0 })
            rows = rows.Where(row => query.Statuses.Contains(row.Order.Status));

        if (query.CreatedFrom is DateTimeOffset createdFrom)
            rows = rows.Where(row => row.Order.CreatedAt >= createdFrom.UtcDateTime);
        if (query.CreatedTo is DateTimeOffset createdTo)
            rows = rows.Where(row => row.Order.CreatedAt < createdTo.UtcDateTime);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = EscapeLikePattern(query.Search.Trim());
            var pattern = $"%{term}%";
            rows = rows.Where(row =>
                EF.Functions.ILike(row.Order.Id.ToString(), pattern, "\\") ||
                EF.Functions.ILike(row.Order.DisplayNumber.ToString(), pattern, "\\") ||
                EF.Functions.ILike(row.Person.FirstName + " " + row.Person.LastName, pattern, "\\") ||
                EF.Functions.ILike(row.Person.FirstName, pattern, "\\") ||
                EF.Functions.ILike(row.Person.LastName, pattern, "\\") ||
                EF.Functions.ILike(row.Customer.PhoneE164, pattern, "\\") ||
                (row.Person.Email != null && EF.Functions.ILike(row.Person.Email, pattern, "\\")) ||
                EF.Functions.ILike(row.Device.Brand, pattern, "\\") ||
                EF.Functions.ILike(row.Device.Model, pattern, "\\") ||
                EF.Functions.ILike(row.Device.SerialNumber, pattern, "\\"));
        }

        var totalItems = await rows.LongCountAsync(cancellationToken);
        var descending = query.SortDirection == "desc";
        var pageRows = query.SortBy.Equals("displayNumber", StringComparison.OrdinalIgnoreCase)
            ? await (descending
                ? rows.OrderByDescending(row => row.Order.DisplayNumber).ThenByDescending(row => row.Order.Id)
                : rows.OrderBy(row => row.Order.DisplayNumber).ThenBy(row => row.Order.Id))
                .Skip((query.Page - 1) * query.PageSize)
                .Take(query.PageSize)
                .Select(row => new ServiceOrderListItemDto(
                    row.Order.Id.ToString(),
                    row.Order.DisplayNumber,
                    row.Order.Status,
                    row.Order.TechnicalOutcome,
                    DateTime.SpecifyKind(row.Order.CreatedAt, DateTimeKind.Utc),
                    new ServiceOrderListCustomerDto(
                        row.Customer.Id.ToString(),
                        (row.Person.FirstName + " " + row.Person.LastName).Trim(),
                        row.Customer.PhoneE164,
                        row.Person.Email),
                    new ServiceOrderListDeviceDto(row.Device.Brand, row.Device.Model, row.Device.SerialNumber),
                    row.Order.BalanceDue))
                .ToListAsync(cancellationToken)
            : await (descending
                ? rows.OrderByDescending(row => row.Order.CreatedAt).ThenByDescending(row => row.Order.Id)
                : rows.OrderBy(row => row.Order.CreatedAt).ThenBy(row => row.Order.Id))
                .Skip((query.Page - 1) * query.PageSize)
                .Take(query.PageSize)
                .Select(row => new ServiceOrderListItemDto(
                    row.Order.Id.ToString(),
                    row.Order.DisplayNumber,
                    row.Order.Status,
                    row.Order.TechnicalOutcome,
                    DateTime.SpecifyKind(row.Order.CreatedAt, DateTimeKind.Utc),
                    new ServiceOrderListCustomerDto(
                        row.Customer.Id.ToString(),
                        (row.Person.FirstName + " " + row.Person.LastName).Trim(),
                        row.Customer.PhoneE164,
                        row.Person.Email),
                    new ServiceOrderListDeviceDto(row.Device.Brand, row.Device.Model, row.Device.SerialNumber),
                    row.Order.BalanceDue))
                .ToListAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        var totalPages = totalItems == 0 ? 0 : (int)Math.Ceiling(totalItems / (double)query.PageSize);
        return new ServiceOrderListResponseDto(pageRows, query.Page, query.PageSize, totalItems, totalPages);
    }

    private static string EscapeLikePattern(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
}
