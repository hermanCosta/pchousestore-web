using System.Data;
using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.ServiceOrders.Listing;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Queries;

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
        await dbContext.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY;", cancellationToken);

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
            var pattern = $"%{EscapeLikePattern(query.Search.Trim())}%";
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

        var projected = rows.Select(row => new ServiceOrderListProjection(
            row.Order.Id,
            row.Order.DisplayNumber,
            row.Order.Status,
            row.Order.TechnicalOutcome,
            row.Order.CreatedAt,
            row.Customer.Id,
            (row.Person.FirstName + " " + row.Person.LastName).Trim(),
            row.Customer.PhoneE164,
            row.Person.Email,
            row.Device.Brand,
            row.Device.Model,
            row.Device.SerialNumber,
            row.Order.BalanceDue));

        var totalItems = await projected.LongCountAsync(cancellationToken);
        var descending = query.SortDirection == "desc";
        var ordered = query.SortBy.Equals("displayNumber", StringComparison.OrdinalIgnoreCase)
            ? descending
                ? projected.OrderByDescending(row => row.DisplayNumber).ThenByDescending(row => row.Id)
                : projected.OrderBy(row => row.DisplayNumber).ThenBy(row => row.Id)
            : descending
                ? projected.OrderByDescending(row => row.CreatedAtUtc).ThenByDescending(row => row.Id)
                : projected.OrderBy(row => row.CreatedAtUtc).ThenBy(row => row.Id);

        var pageRows = await ordered
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(row => new ServiceOrderListItemDto(
                row.Id.ToString(),
                row.DisplayNumber,
                row.Status,
                row.TechnicalOutcome,
                row.CreatedAtUtc,
                new ServiceOrderListCustomerDto(
                    row.CustomerId.ToString(),
                    row.CustomerDisplayName,
                    row.CustomerPhone,
                    row.CustomerEmail),
                new ServiceOrderListDeviceDto(row.DeviceBrand, row.DeviceModel, row.DeviceSerialNumber),
                row.BalanceDue))
            .ToListAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        var totalPages = totalItems == 0 ? 0 : (int)Math.Ceiling(totalItems / (double)query.PageSize);
        return new ServiceOrderListResponseDto(pageRows, query.Page, query.PageSize, totalItems, totalPages);
    }

    private static string EscapeLikePattern(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

    private sealed record ServiceOrderListProjection(
        long Id,
        long DisplayNumber,
        string Status,
        string? TechnicalOutcome,
        DateTime CreatedAtUtc,
        long CustomerId,
        string CustomerDisplayName,
        string CustomerPhone,
        string? CustomerEmail,
        string DeviceBrand,
        string DeviceModel,
        string DeviceSerialNumber,
        decimal BalanceDue);
}
