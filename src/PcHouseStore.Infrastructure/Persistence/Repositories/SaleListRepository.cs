using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.Finance.Refunds;
using PcHouseStore.Application.Sales.Listing;
using PcHouseStore.Application.Security;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Queries;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class SaleListRepository(
    PcHouseStoreDbContext dbContext,
    IShopSessionContext shopSession) : ISaleListRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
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

    public async Task<SaleDetailsDto?> GetDetailsAsync(
        long saleId,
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

        var sale = await dbContext.Sales.AsNoTracking().SingleOrDefaultAsync(
            row => row.Id == saleId && row.CompanyId == companyId && row.ShopId == shopId,
            cancellationToken);
        if (sale is null)
            return null;

        var customer = await (
            from row in dbContext.Customers.AsNoTracking()
            join person in dbContext.People.AsNoTracking()
                on new { row.PersonId, row.CompanyId }
                equals new { PersonId = person.Id, person.CompanyId }
            where row.Id == sale.CustomerId && row.CompanyId == companyId
            select new
            {
                CustomerId = row.Id,
                CustomerName = (person.FirstName + " " + person.LastName).Trim(),
                CustomerPhone = row.PhoneE164
            }).SingleAsync(cancellationToken);

        var settledPayments = await dbContext.PaymentTransactions.AsNoTracking()
            .Where(payment => payment.CompanyId == companyId && payment.ShopId == shopId &&
                              payment.SaleId == sale.Id && payment.Kind == "PAYMENT" &&
                              payment.Status == "SETTLED")
            .OrderBy(payment => payment.CreatedAt)
            .ThenBy(payment => payment.Id)
            .Select(payment => new
            {
                payment.Id,
                payment.AmountApplied,
                payment.CreatedAt,
                SettledAtUtc = payment.SettledAt
            })
            .ToArrayAsync(cancellationToken);
        var amountPaid = settledPayments.Sum(payment => payment.AmountApplied);
        var balanceDue = sale.Total - amountPaid;

        var paymentIds = settledPayments.Select(payment => payment.Id).ToArray();
        var paymentAllocations = await (from allocation in dbContext.PaymentAllocations.AsNoTracking()
                                        join paymentMethod in dbContext.PaymentMethods.AsNoTracking()
                                            on allocation.PaymentMethodId equals paymentMethod.Id
                                        where paymentIds.Contains(allocation.PaymentTransactionId)
                                        orderby allocation.Id
                                        select new
                                        {
                                            allocation.Id,
                                            allocation.PaymentTransactionId,
                                            PaymentMethodCode = paymentMethod.Code,
                                            allocation.AmountApplied,
                                            allocation.ProviderReference
                                        }).ToArrayAsync(cancellationToken);

        var originalAllocationIds = paymentAllocations.Select(allocation => allocation.Id).ToArray();
        var reservedRefundAmounts = originalAllocationIds.Length == 0
            ? new Dictionary<long, decimal>()
            : await (from refundAllocation in dbContext.PaymentAllocations.AsNoTracking()
                     join refundTransaction in dbContext.PaymentTransactions.AsNoTracking()
                         on refundAllocation.PaymentTransactionId equals refundTransaction.Id
                     where refundAllocation.OriginalPaymentAllocationId.HasValue &&
                           originalAllocationIds.Contains(refundAllocation.OriginalPaymentAllocationId.Value) &&
                           (refundTransaction.Kind == "REFUND" || refundTransaction.Kind == "DEPOSIT_REFUND") &&
                           (refundTransaction.Status == "PENDING" || refundTransaction.Status == "SETTLED" ||
                            refundTransaction.Status == "REVERSED")
                     group refundAllocation by refundAllocation.OriginalPaymentAllocationId!.Value
                into refundGroup
                     select new
                     {
                         OriginalAllocationId = refundGroup.Key,
                         AmountReserved = refundGroup.Sum(allocation => allocation.AmountApplied)
                     }).ToDictionaryAsync(
                         row => row.OriginalAllocationId,
                         row => row.AmountReserved,
                         cancellationToken);

        var payments = settledPayments.Select(payment => new SalePaymentDto(
            payment.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            payment.AmountApplied,
            payment.CreatedAt,
            payment.SettledAtUtc!.Value,
            paymentAllocations
                .Where(allocation => allocation.PaymentTransactionId == payment.Id)
                .Select(allocation => new SalePaymentAllocationDto(
                    allocation.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    allocation.PaymentMethodCode,
                    allocation.AmountApplied,
                    Math.Max(allocation.AmountApplied -
                        reservedRefundAmounts.GetValueOrDefault(allocation.Id), 0m),
                    allocation.ProviderReference))
                .ToArray())).ToArray();

        var refundTransactions = await dbContext.PaymentTransactions.AsNoTracking()
            .Where(payment => payment.CompanyId == companyId && payment.ShopId == shopId &&
                              payment.SaleId == sale.Id && payment.Kind == "REFUND")
            .OrderByDescending(payment => payment.CreatedAt)
            .ThenByDescending(payment => payment.Id)
            .Select(payment => new
            {
                payment.Id,
                payment.OriginalTransactionId,
                payment.Status,
                payment.AmountApplied,
                payment.CurrencyCode,
                payment.Reason,
                payment.CreatedAt,
                payment.SettledAt
            })
            .ToArrayAsync(cancellationToken);
        var refundIds = refundTransactions.Select(refund => refund.Id).ToArray();
        var refundAllocations = await (from allocation in dbContext.PaymentAllocations.AsNoTracking()
                                       join paymentMethod in dbContext.PaymentMethods.AsNoTracking()
                                           on allocation.PaymentMethodId equals paymentMethod.Id
                                       where refundIds.Contains(allocation.PaymentTransactionId)
                                       orderby allocation.Id
                                       select new
                                       {
                                           allocation.Id,
                                           allocation.PaymentTransactionId,
                                           allocation.OriginalPaymentAllocationId,
                                           PaymentMethodCode = paymentMethod.Code,
                                           allocation.AmountApplied,
                                           allocation.CashPaidOut,
                                           allocation.CardRefundedAmount,
                                           allocation.ProviderReference
                                       }).ToArrayAsync(cancellationToken);
        var refunds = refundTransactions.Select(refund => new PaymentRefundDto(
            refund.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "SALE",
            sale.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            refund.OriginalTransactionId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
            "REFUND",
            refund.Status,
            refund.AmountApplied,
            refund.CurrencyCode,
            refund.Reason ?? string.Empty,
            refund.CreatedAt,
            refund.SettledAt,
            refundAllocations
                .Where(allocation => allocation.PaymentTransactionId == refund.Id)
                .Select(allocation => new PaymentRefundAllocationDto(
                    allocation.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    allocation.OriginalPaymentAllocationId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
                    allocation.PaymentMethodCode,
                    allocation.AmountApplied,
                    allocation.CashPaidOut,
                    allocation.CardRefundedAmount,
                    allocation.ProviderReference))
                .ToArray())).ToArray();

        var deliveryEvent = await dbContext.SaleEvents.AsNoTracking()
            .Where(saleEvent => saleEvent.CompanyId == companyId &&
                                saleEvent.SaleId == sale.Id &&
                                saleEvent.EventType == "SALE_DELIVERED")
            .Select(saleEvent => new { saleEvent.OccurredAt, saleEvent.PayloadJson })
            .SingleOrDefaultAsync(cancellationToken);
        string? deliveredByEmployeeNameSnapshot = null;
        if (deliveryEvent is not null)
        {
            using var deliveryPayload = JsonDocument.Parse(deliveryEvent.PayloadJson);
            if (deliveryPayload.RootElement.TryGetProperty(
                    "employeeNameSnapshot", out var employeeNameElement) &&
                employeeNameElement.ValueKind == JsonValueKind.String)
                deliveredByEmployeeNameSnapshot = employeeNameElement.GetString();
        }

        var cancellationEvent = await dbContext.SaleEvents.AsNoTracking()
            .Where(saleEvent => saleEvent.CompanyId == companyId &&
                                saleEvent.SaleId == sale.Id &&
                                saleEvent.EventType == "SALE_CANCELLED")
            .Select(saleEvent => new { saleEvent.OccurredAt, saleEvent.PayloadJson })
            .SingleOrDefaultAsync(cancellationToken);
        string? cancellationReason = null;
        string? cancelledByEmployeeNameSnapshot = null;
        int? releasedReservationQuantity = null;
        if (cancellationEvent is not null)
        {
            using var cancellationPayload = JsonDocument.Parse(cancellationEvent.PayloadJson);
            var payload = cancellationPayload.RootElement;
            if (payload.TryGetProperty("reason", out var reasonElement) &&
                reasonElement.ValueKind == JsonValueKind.String)
                cancellationReason = reasonElement.GetString();
            if (payload.TryGetProperty("employeeNameSnapshot", out var employeeNameElement) &&
                employeeNameElement.ValueKind == JsonValueKind.String)
                cancelledByEmployeeNameSnapshot = employeeNameElement.GetString();
            if (payload.TryGetProperty("releasedReservationQuantity", out var releasedElement) &&
                releasedElement.TryGetInt32(out var releasedQuantity))
                releasedReservationQuantity = releasedQuantity;
        }

        var saleItems = await dbContext.SaleItems.AsNoTracking()
            .Where(item => item.SaleId == sale.Id && item.CompanyId == companyId)
            .OrderBy(item => item.Id)
            .ToListAsync(cancellationToken);
        var creationEventPayload = await dbContext.SaleEvents.AsNoTracking()
            .Where(saleEvent => saleEvent.CompanyId == companyId &&
                                saleEvent.SaleId == sale.Id &&
                                saleEvent.EventType == "SALE_CREATED")
            .Select(saleEvent => saleEvent.PayloadJson)
            .SingleOrDefaultAsync(cancellationToken);
        var refurbishedUnitSnapshots = ReadRefurbishedUnitSnapshots(creationEventPayload);
        var productIds = saleItems
            .Where(item => item.ItemKindSnapshot == "PRODUCT")
            .Select(item => item.CatalogItemId)
            .Distinct()
            .ToArray();

        var catalogue = await dbContext.CatalogItems.AsNoTracking()
            .Where(item => item.CompanyId == companyId && productIds.Contains(item.Id))
            .Select(item => new { item.Id, item.InventoryTrackingMode })
            .ToDictionaryAsync(item => item.Id, cancellationToken);

        var serializedUnitIds = saleItems
            .Where(item => item.RefurbishedUnitId.HasValue)
            .Select(item => item.RefurbishedUnitId!.Value)
            .Distinct()
            .ToArray();
        var serializedUnitStates = new Dictionary<long, (string Status, long? CurrentShopId)>();
        if (serializedUnitIds.Length > 0)
        {
            var serializedUnits = await dbContext.RefurbishedUnits.AsNoTracking()
                .Where(unit => unit.CompanyId == companyId && serializedUnitIds.Contains(unit.Id))
                .Select(unit => new { unit.Id, unit.Status, unit.CurrentShopId })
                .ToListAsync(cancellationToken);
            serializedUnitStates = serializedUnits.ToDictionary(
                unit => unit.Id, unit => (unit.Status, unit.CurrentShopId));
        }

        var reservableProductIds = catalogue
            .Where(pair => pair.Value.InventoryTrackingMode == "QUANTITY")
            .Select(pair => pair.Key)
            .ToArray();

        var reservations = await dbContext.InventoryReservationLines.AsNoTracking()
            .Where(line => line.SaleId == sale.Id && line.CompanyId == companyId &&
                           line.ShopId == shopId && line.SaleItemId != null)
            .GroupBy(line => line.SaleItemId!.Value)
            .Select(group => new
            {
                SaleItemId = group.Key,
                ActiveReservedQuantity = group.Sum(line => line.QuantityReserved - line.QuantityConsumed +
                    line.QuantityReversed - line.QuantityReleased)
            })
            .ToDictionaryAsync(row => row.SaleItemId, row => row.ActiveReservedQuantity, cancellationToken);

        var inventories = await dbContext.ShopInventories.AsNoTracking()
            .Where(inventory => inventory.CompanyId == companyId && inventory.ShopId == shopId &&
                                reservableProductIds.Contains(inventory.ProductCatalogItemId))
            .ToDictionaryAsync(inventory => inventory.ProductCatalogItemId, cancellationToken);

        var lines = saleItems.Select(item =>
        {
            var quantityTracked = catalogue.TryGetValue(item.CatalogItemId, out var catalogueItem) &&
                                  catalogueItem.InventoryTrackingMode == "QUANTITY";
            var serializedAvailable = item.RefurbishedUnitId is long unitId &&
                                      serializedUnitStates.TryGetValue(unitId, out var unitState) &&
                                      unitState.Status == "AVAILABLE" &&
                                      unitState.CurrentShopId == shopId;
            var serializedReserved = item.RefurbishedUnitId is long reservedUnitId &&
                                     serializedUnitStates.TryGetValue(reservedUnitId, out var reservedState) &&
                                     reservedState.Status == "RESERVED" &&
                                     reservedState.CurrentShopId == shopId;
            var canReserve = sale.Status == "OPEN" &&
                             item.ItemKindSnapshot == "PRODUCT" &&
                             ((quantityTracked && balanceDue > 0m) ||
                              serializedAvailable || serializedReserved);
            var activeReserved = reservations.TryGetValue(item.Id, out var quantity)
                ? quantity
                : 0;
            if (item.RefurbishedUnitId.HasValue && serializedReserved)
                activeReserved = 1;
            int? availableStock = null;
            if (quantityTracked)
            {
                var availableInventory = inventories.GetValueOrDefault(item.CatalogItemId);
                availableStock = availableInventory is null
                    ? 0
                    : Math.Max(availableInventory.QuantityOnHand - availableInventory.QuantityReserved, 0);
            }
            else if (item.RefurbishedUnitId.HasValue)
            {
                availableStock = serializedAvailable ? 1 : 0;
            }

            return new SaleDetailsLineDto(
                item.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                item.CatalogItemId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                item.ItemKindSnapshot,
                item.DescriptionSnapshot,
                item.Quantity,
                item.UnitPrice,
                item.LineTotal,
                item.RefurbishedUnitId?.ToString(System.Globalization.CultureInfo.InvariantCulture),
                item.RefurbishedUnitId is long refurbishedUnitId &&
                    refurbishedUnitSnapshots.TryGetValue(refurbishedUnitId, out var unitSnapshot)
                    ? unitSnapshot
                    : null,
                activeReserved,
                availableStock,
                canReserve);
        }).ToArray();

        return new SaleDetailsDto(
            sale.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            sale.Status,
            sale.CreatedAt,
            customer.CustomerId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            customer.CustomerName,
            customer.CustomerPhone,
            sale.CurrencyCode,
            sale.Total,
            amountPaid,
            balanceDue,
            deliveryEvent?.OccurredAt,
            deliveredByEmployeeNameSnapshot,
            cancellationEvent?.OccurredAt,
            cancelledByEmployeeNameSnapshot,
            cancellationReason,
            releasedReservationQuantity,
            lines,
            payments,
            refunds);
    }

    private static Dictionary<long, SaleRefurbishedUnitSnapshotDto> ReadRefurbishedUnitSnapshots(
        string? payloadJson)
    {
        var snapshots = new Dictionary<long, SaleRefurbishedUnitSnapshotDto>();
        if (string.IsNullOrWhiteSpace(payloadJson))
            return snapshots;

        using var document = JsonDocument.Parse(payloadJson);
        if (!document.RootElement.TryGetProperty("lines", out var lines) ||
            lines.ValueKind != JsonValueKind.Array)
            return snapshots;

        foreach (var line in lines.EnumerateArray())
        {
            if (!line.TryGetProperty("refurbishedUnitId", out var unitIdElement) ||
                !unitIdElement.TryGetInt64(out var unitId) ||
                !line.TryGetProperty("refurbishedUnitSnapshot", out var snapshotElement) ||
                snapshotElement.ValueKind != JsonValueKind.Object)
                continue;

            var snapshot = snapshotElement.Deserialize<SaleRefurbishedUnitSnapshotDto>(JsonOptions);
            if (snapshot is not null)
                snapshots[unitId] = snapshot;
        }

        return snapshots;
    }

}
