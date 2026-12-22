using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.ServiceOrders.Details;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class ServiceOrderDetailRepository(PcHouseStoreDbContext db) : IServiceOrderDetailRepository
{
    public async Task<ServiceOrderDetailCoreDto?> GetCoreAsync(long companyId, long shopId, long serviceOrderId,
        CancellationToken cancellationToken = default)
    {
        if (companyId <= 0) throw new ArgumentOutOfRangeException(nameof(companyId));
        if (shopId <= 0) throw new ArgumentOutOfRangeException(nameof(shopId));
        if (serviceOrderId <= 0) throw new ArgumentOutOfRangeException(nameof(serviceOrderId));

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY;", cancellationToken);

        var core = await (
            from order in db.ServiceOrders.AsNoTracking()
            join customer in db.Customers.AsNoTracking()
                on new { order.CustomerId, order.CompanyId } equals new { CustomerId = customer.Id, customer.CompanyId }
            join person in db.People.AsNoTracking()
                on new { customer.PersonId, customer.CompanyId } equals new { PersonId = person.Id, person.CompanyId }
            join device in db.Devices.AsNoTracking()
                on new { order.DeviceId, order.CompanyId } equals new { DeviceId = device.Id, device.CompanyId }
            where order.Id == serviceOrderId && order.CompanyId == companyId && order.ShopId == shopId
            select new { Order = order, Customer = customer, Person = person, Device = device })
            .SingleOrDefaultAsync(cancellationToken);

        if (core is null)
        {
            await transaction.CommitAsync(cancellationToken);
            return null;
        }

        var items = await db.ServiceOrderItems.AsNoTracking()
            .Where(item => item.CompanyId == companyId && item.ServiceOrderId == serviceOrderId && item.RemovedAt == null)
            .OrderBy(item => item.Id)
            .Select(item => new ServiceOrderDetailLineDto(
                item.Id.ToString(CultureInfo.InvariantCulture), item.CatalogItemId.ToString(CultureInfo.InvariantCulture),
                item.ItemType, item.NameSnapshot, item.DescriptionSnapshot, item.Quantity, item.UnitPrice,
                item.Discount, item.TaxableAmount, item.TaxCodeSnapshot, item.TaxRateSnapshot, item.TaxAmount, item.LineTotal))
            .ToArrayAsync(cancellationToken);

        var faults = await db.ServiceOrderFaults.AsNoTracking()
            .Where(fault => fault.ServiceOrderId == serviceOrderId && fault.RemovedAt == null)
            .OrderBy(fault => fault.Id)
            .Select(fault => new ServiceOrderDetailFaultDto(
                fault.Id.ToString(CultureInfo.InvariantCulture), fault.FaultId.ToString(CultureInfo.InvariantCulture),
                fault.DescriptionSnapshot))
            .ToArrayAsync(cancellationToken);

        var lineEditsLocked =
            await db.InventoryReservationLines.AsNoTracking().AnyAsync(
                line => line.ServiceOrderId == serviceOrderId && line.CompanyId == companyId, cancellationToken) ||
            await db.PaymentTransactions.AsNoTracking().AnyAsync(
                payment => payment.ServiceOrderId == serviceOrderId && payment.Kind == "PAYMENT", cancellationToken) ||
            await db.DepositApplications.AsNoTracking().AnyAsync(
                application => application.ServiceOrderId == serviceOrderId, cancellationToken);

        var result = new ServiceOrderDetailCoreDto(
            core.Order.Id.ToString(CultureInfo.InvariantCulture), core.Order.DisplayNumber, core.Order.Status,
            core.Order.TechnicalOutcome, core.Order.CreatedAt, core.Order.PickedAt, core.Order.CurrencyCode,
            core.Order.BadSector,
            new ServiceOrderDetailCustomerDto(core.Customer.Id.ToString(CultureInfo.InvariantCulture),
                (core.Person.FirstName + " " + core.Person.LastName).Trim(), core.Customer.PhoneE164, core.Person.Email),
            new ServiceOrderDetailDeviceDto(core.Device.Id.ToString(CultureInfo.InvariantCulture),
                core.Device.Brand, core.Device.Model, core.Device.SerialNumber),
            items, faults, lineEditsLocked);

        await transaction.CommitAsync(cancellationToken);
        return result;
    }
}
