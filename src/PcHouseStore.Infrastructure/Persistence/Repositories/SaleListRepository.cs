using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.Sales.Listing;
using PcHouseStore.Application.Security;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class SaleListRepository(
    PcHouseStoreDbContext dbContext,
    IShopSessionContext shopSession) : ISaleListRepository
{
    public async Task<SaleListPageDto> ListAsync(
        SaleListQuery query,
        CancellationToken cancellationToken = default)
    {
        var companyId = shopSession.CompanyId;
        var shopId = shopSession.ShopId;
        var activeScope = await dbContext.Shops.AsNoTracking().AnyAsync(
            shop => shop.Id == shopId && shop.CompanyId == companyId && shop.IsActive,
            cancellationToken);
        var activeCompany = await dbContext.Companies.AsNoTracking().AnyAsync(
            company => company.Id == companyId && company.IsActive,
            cancellationToken);
        if (!activeScope || !activeCompany)
            throw new UnauthorizedAccessException("The active ShopSession is no longer valid.");

        var sales = from sale in dbContext.Sales.AsNoTracking()
                    join customer in dbContext.Customers.AsNoTracking()
                        on new { sale.CustomerId, sale.CompanyId }
                        equals new { CustomerId = customer.Id, customer.CompanyId }
                    join person in dbContext.People.AsNoTracking()
                        on new { customer.PersonId, customer.CompanyId }
                        equals new { PersonId = person.Id, person.CompanyId }
                    where sale.CompanyId == companyId && sale.ShopId == shopId
                    select new
                    {
                        Sale = sale,
                        Customer = customer,
                        Person = person,
                        LineCount = dbContext.SaleItems.Count(item =>
                            item.SaleId == sale.Id && item.CompanyId == companyId)
                    };

        if (query.Statuses is { Count: > 0 })
            sales = sales.Where(row => query.Statuses.Contains(row.Sale.Status));

        if (query.CreatedFrom is DateTimeOffset createdFrom)
            sales = sales.Where(row => row.Sale.CreatedAt >= createdFrom.UtcDateTime);
        if (query.CreatedTo is DateTimeOffset createdTo)
            sales = sales.Where(row => row.Sale.CreatedAt <= createdTo.UtcDateTime);

        if (query.Search is { Length: > 0 } search)
        {
            var pattern = $"%{search}%";
            if (long.TryParse(search, out var saleId))
            {
                sales = sales.Where(row => row.Sale.Id == saleId ||
                    EF.Functions.ILike(row.Person.FirstName + " " + row.Person.LastName, pattern) ||
                    EF.Functions.ILike(row.Customer.PhoneE164, pattern));
            }
            else
            {
                sales = sales.Where(row =>
                    EF.Functions.ILike(row.Person.FirstName + " " + row.Person.LastName, pattern) ||
                    EF.Functions.ILike(row.Customer.PhoneE164, pattern));
            }
        }

        var totalCount = await sales.LongCountAsync(cancellationToken);
        var ordered = query.SortDirection == "asc"
            ? sales.OrderBy(row => row.Sale.CreatedAt).ThenBy(row => row.Sale.Id)
            : sales.OrderByDescending(row => row.Sale.CreatedAt).ThenByDescending(row => row.Sale.Id);
        var skip = checked((query.Page - 1) * query.PageSize);
        var rows = await ordered.Skip(skip).Take(query.PageSize).ToListAsync(cancellationToken);
        var items = rows.Select(row => new SaleListItemDto(
            row.Sale.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            row.Sale.Status,
            row.Sale.CreatedAt,
            row.Customer.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            $"{row.Person.FirstName} {row.Person.LastName}".Trim(),
            row.Customer.PhoneE164,
            row.Sale.Total,
            row.Sale.CurrencyCode,
            row.LineCount)).ToArray();

        var totalPages = totalCount == 0
            ? 0
            : (int)Math.Ceiling(totalCount / (double)query.PageSize);
        return new SaleListPageDto(items, query.Page, query.PageSize, totalCount, totalPages);
    }
}
