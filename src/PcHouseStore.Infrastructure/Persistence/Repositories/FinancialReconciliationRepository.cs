using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PcHouseStore.Application.Finance.Reconciliation;
using PcHouseStore.Application.Security;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class FinancialReconciliationRepository(
    PcHouseStoreDbContext db,
    IShopSessionContext shopSession,
    TimeProvider timeProvider) : IFinancialReconciliationRepository
{
    private sealed record ReconciliationSource(long Id, long ServiceOrderId, decimal AmountApplied);
    private sealed record ReconciliationReference(string SourceType, long SourceId);
    private sealed record DepositSnapshot(long Id, long ServiceOrderId, string CurrencyCode,
        decimal TargetAmount, decimal AvailableHeld, string Status, string TermsSnapshot);
    private sealed record DepositPaymentSource(long Id, long ServiceDepositId,
        long ShopId, string Kind, string Status, string CurrencyCode, decimal AmountApplied);
    private sealed record DepositApplicationSource(long Id, long ServiceDepositId, long ServiceOrderId,
        long ShopId, decimal AmountApplied);
    private sealed record DepositEventSource(long Id, long ServiceDepositId, long ServiceOrderId,
        long ShopId, long EmployeeId, string EventType, decimal Amount, long? PaymentTransactionId,
        long? DepositApplicationId, string? Reason, string? TermsSnapshot, string? EvidenceReference);
    private sealed record PaymentSnapshot(long Id, long ShopId, long? SaleId, long? ServiceOrderId,
        long? ServiceDepositId, string Kind, string Status, string CurrencyCode, decimal AmountApplied,
        decimal CashRoundingAdjustment, long? OriginalTransactionId, DateTime? SettledAt);
    private sealed record AllocationSnapshot(long Id, long PaymentTransactionId, string MethodCode,
        decimal AmountApplied, decimal? AmountTendered, decimal? ChangeAmount, decimal? CashPaidOut,
        decimal? CardRefundedAmount, long? OriginalPaymentAllocationId, string? ProviderReference);
    private sealed record SaleSnapshot(long Id, decimal Total);
    private sealed record SaleItemSnapshot(long Id, long SaleId, long CatalogItemId, int Quantity, string ItemKindSnapshot);
    private sealed record SaleConsumptionSnapshot(long Id, long SaleId, long? SaleItemId, long ShopId, long ProductCatalogItemId, int QuantityDelta);
    private const string CheckSetVersion = "FIN-01-V5";

    public async Task<FinancialReconciliationRunDto> RunServiceOrderBalanceCheckAsync(
        ValidatedEmployee actor, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead, cancellationToken);

        var companyId = shopSession.CompanyId;
        var shopId = shopSession.ShopId;
        var shop = await db.Shops.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == shopId && item.CompanyId == companyId, cancellationToken);
        if (shop is null)
            throw new FinancialReconciliationException(
                "shop_session_invalid", "The active ShopSession does not resolve to a Shop in this Company.", 401);

        TimeZoneInfo timeZone;
        try
        {
            timeZone = TimeZoneInfo.FindSystemTimeZoneById(shop.TimeZone);
        }
        catch (TimeZoneNotFoundException exception)
        {
            throw new FinancialReconciliationException(
                "shop_timezone_invalid", "The Shop timezone is not configured with a valid system timezone.", 422, exception);
        }
        catch (InvalidTimeZoneException exception)
        {
            throw new FinancialReconciliationException(
                "shop_timezone_invalid", "The Shop timezone configuration is invalid.", 422, exception);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var businessDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now, timeZone));
        var orders = await db.ServiceOrders.AsNoTracking()
            .Where(order => order.CompanyId == companyId && order.ShopId == shopId)
            .Select(order => new
            {
                order.Id,
                order.DisplayNumber,
                order.Total,
                order.BalanceDue,
                order.CurrencyCode
            })
            .OrderBy(order => order.Id)
            .ToListAsync(cancellationToken);

        var orderIds = orders.Select(order => order.Id).ToArray();
        var payments = orderIds.Length == 0
            ? new List<ReconciliationSource>()
            : await db.PaymentTransactions.AsNoTracking()
                .Where(payment =>
                    payment.CompanyId == companyId &&
                    payment.ServiceOrderId.HasValue &&
                    orderIds.Contains(payment.ServiceOrderId.Value) &&
                    payment.Kind == "PAYMENT" &&
                    payment.Status == "SETTLED")
                .Select(payment => new ReconciliationSource(
                    payment.Id, payment.ServiceOrderId!.Value, payment.AmountApplied))
                .ToListAsync(cancellationToken);

        var orderDepositApplications = orderIds.Length == 0
            ? new List<ReconciliationSource>()
            : await db.DepositApplications.AsNoTracking()
                .Where(application => application.CompanyId == companyId &&
                                      orderIds.Contains(application.ServiceOrderId))
                .Select(application => new ReconciliationSource(
                    application.Id, application.ServiceOrderId, application.AmountApplied))
                .ToListAsync(cancellationToken);

        var paymentsByOrder = payments.GroupBy(item => item.ServiceOrderId)
            .ToDictionary(group => group.Key, group => group.ToArray());
        var depositsByOrder = orderDepositApplications.GroupBy(item => item.ServiceOrderId)
            .ToDictionary(group => group.Key, group => group.ToArray());

        var findings = new List<FinancialReconciliationFindingRecord>();
        foreach (var order in orders)
        {
            var orderPayments = paymentsByOrder.GetValueOrDefault(order.Id) ?? [];
            var orderDeposits = depositsByOrder.GetValueOrDefault(order.Id) ?? [];
            var expected = decimal.Round(
                order.Total - orderPayments.Sum(item => item.AmountApplied) -
                orderDeposits.Sum(item => item.AmountApplied), 2);
            var observed = decimal.Round(order.BalanceDue, 2);
            if (expected == observed)
                continue;

            findings.Add(new FinancialReconciliationFindingRecord
            {
                CompanyId = companyId,
                ShopId = shopId,
                CheckCode = "SERVICE_ORDER_BALANCE_MISMATCH",
                Severity = "ERROR",
                AggregateType = "SERVICE_ORDER",
                AggregateId = order.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ExpectedAmount = expected,
                ObservedAmount = observed,
                CurrencyCode = order.CurrencyCode,
                Message = $"Service Order #{order.DisplayNumber} has BalanceDue {observed:0.00} EUR; the ledger-derived balance is {expected:0.00} EUR.",
                SourceReferencesJson = JsonSerializer.Serialize(
                    new[] { new ReconciliationReference("SERVICE_ORDER", order.Id) }
                        .Concat(orderPayments.Select(item =>
                            new ReconciliationReference("PAYMENT_TRANSACTION", item.Id)))
                        .Concat(orderDeposits.Select(item =>
                            new ReconciliationReference("DEPOSIT_APPLICATION", item.Id))),
                    JsonSerializerOptions.Web),
                CreatedAt = now
            });
        }

        var depositSnapshots = await db.ServiceDeposits.AsNoTracking()
            .Where(deposit => deposit.CompanyId == companyId && deposit.ShopId == shopId)
            .OrderBy(deposit => deposit.Id)
            .Select(deposit => new DepositSnapshot(
                deposit.Id, deposit.ServiceOrderId, deposit.CurrencyCode, deposit.TargetAmount,
                deposit.AvailableHeld, deposit.Status, deposit.TermsSnapshot))
            .ToListAsync(cancellationToken);
        var depositIds = depositSnapshots.Select(deposit => deposit.Id).ToArray();
        var depositPayments = depositIds.Length == 0
            ? new List<DepositPaymentSource>()
            : await db.PaymentTransactions.AsNoTracking()
                .Where(payment => payment.CompanyId == companyId &&
                                  payment.ServiceDepositId.HasValue &&
                                  depositIds.Contains(payment.ServiceDepositId.Value) &&
                                  (payment.Kind == "DEPOSIT_RECEIPT" || payment.Kind == "DEPOSIT_REFUND"))
                .Select(payment => new DepositPaymentSource(
                    payment.Id, payment.ServiceDepositId!.Value, payment.ShopId,
                    payment.Kind, payment.Status, payment.CurrencyCode, payment.AmountApplied))
                .ToListAsync(cancellationToken);
        var depositApplications = depositIds.Length == 0
            ? new List<DepositApplicationSource>()
            : await db.DepositApplications.AsNoTracking()
                .Where(application => application.CompanyId == companyId &&
                                      depositIds.Contains(application.ServiceDepositId))
                .Select(application => new DepositApplicationSource(
                    application.Id, application.ServiceDepositId, application.ServiceOrderId,
                    application.ShopId, application.AmountApplied))
                .ToListAsync(cancellationToken);
        var depositEvents = depositIds.Length == 0
            ? new List<DepositEventSource>()
            : await db.ServiceDepositEvents.AsNoTracking()
                .Where(depositEvent => depositEvent.CompanyId == companyId &&
                                       depositIds.Contains(depositEvent.ServiceDepositId))
                .Select(depositEvent => new DepositEventSource(
                    depositEvent.Id, depositEvent.ServiceDepositId, depositEvent.ServiceOrderId,
                    depositEvent.ShopId, depositEvent.EmployeeId, depositEvent.EventType,
                    depositEvent.Amount, depositEvent.PaymentTransactionId,
                    depositEvent.DepositApplicationId, depositEvent.Reason,
                    depositEvent.TermsSnapshot, depositEvent.EvidenceReference))
                .ToListAsync(cancellationToken);

        foreach (var deposit in depositSnapshots)
        {
            var paymentsForDeposit = depositPayments
                .Where(payment => payment.ServiceDepositId == deposit.Id).ToArray();
            var applicationsForDeposit = depositApplications
                .Where(application => application.ServiceDepositId == deposit.Id).ToArray();
            var eventsForDeposit = depositEvents
                .Where(depositEvent => depositEvent.ServiceDepositId == deposit.Id).ToArray();
            var settledReceipts = paymentsForDeposit
                .Where(payment => payment.Kind == "DEPOSIT_RECEIPT" && payment.Status == "SETTLED").ToArray();
            var settledRefunds = paymentsForDeposit
                .Where(payment => payment.Kind == "DEPOSIT_REFUND" && payment.Status == "SETTLED").ToArray();
            var forfeitures = eventsForDeposit.Where(item => item.EventType == "FORFEITED").ToArray();

            var receiptsTotal = settledReceipts.Sum(item => item.AmountApplied);
            var applicationsTotal = applicationsForDeposit.Sum(item => item.AmountApplied);
            var refundsTotal = settledRefunds.Sum(item => item.AmountApplied);
            var forfeituresTotal = forfeitures.Sum(item => item.Amount);
            var expectedHeld = receiptsTotal - applicationsTotal - refundsTotal - forfeituresTotal;
            var hasSourceMismatch = paymentsForDeposit.Any(payment =>
                    payment.CurrencyCode != deposit.CurrencyCode) ||
                applicationsForDeposit.Any(application => application.ServiceOrderId != deposit.ServiceOrderId);

            foreach (var payment in settledReceipts.Concat(settledRefunds))
            {
                var expectedType = payment.Kind == "DEPOSIT_RECEIPT" ? "RECEIVED" : "REFUNDED";
                var matchingEvents = eventsForDeposit
                    .Where(item => item.PaymentTransactionId == payment.Id).ToArray();
                if (matchingEvents.Length != 1 ||
                    matchingEvents[0].EventType != expectedType ||
                    matchingEvents[0].ServiceOrderId != deposit.ServiceOrderId ||
                    matchingEvents[0].ShopId != payment.ShopId ||
                    matchingEvents[0].Amount != payment.AmountApplied)
                    hasSourceMismatch = true;
            }

            foreach (var application in applicationsForDeposit)
            {
                var matchingEvents = eventsForDeposit
                    .Where(item => item.DepositApplicationId == application.Id).ToArray();
                if (matchingEvents.Length != 1 ||
                    matchingEvents[0].EventType != "APPLIED" ||
                    matchingEvents[0].ServiceOrderId != deposit.ServiceOrderId ||
                    matchingEvents[0].ShopId != application.ShopId ||
                    matchingEvents[0].Amount != application.AmountApplied)
                    hasSourceMismatch = true;
            }

            foreach (var depositEvent in eventsForDeposit)
            {
                if (depositEvent.EventType is "RECEIVED" or "REFUNDED")
                {
                    var source = paymentsForDeposit.SingleOrDefault(
                        payment => payment.Id == depositEvent.PaymentTransactionId);
                    var expectedKind = depositEvent.EventType == "RECEIVED"
                        ? "DEPOSIT_RECEIPT"
                        : "DEPOSIT_REFUND";
                    if (source is null || source.Kind != expectedKind || source.Status != "SETTLED" ||
                        source.AmountApplied != depositEvent.Amount ||
                        source.ShopId != depositEvent.ShopId ||
                        depositEvent.ServiceOrderId != deposit.ServiceOrderId)
                        hasSourceMismatch = true;
                }
                else if (depositEvent.EventType == "APPLIED")
                {
                    var source = applicationsForDeposit.SingleOrDefault(
                        application => application.Id == depositEvent.DepositApplicationId);
                    if (source is null || source.AmountApplied != depositEvent.Amount ||
                        source.ShopId != depositEvent.ShopId)
                        hasSourceMismatch = true;
                }
                else if (depositEvent.EventType == "FORFEITED" &&
                         (depositEvent.Amount <= 0m ||
                          string.IsNullOrWhiteSpace(depositEvent.Reason) ||
                          string.IsNullOrWhiteSpace(depositEvent.TermsSnapshot) ||
                          string.IsNullOrWhiteSpace(depositEvent.EvidenceReference) ||
                          depositEvent.TermsSnapshot != deposit.TermsSnapshot))
                {
                    hasSourceMismatch = true;
                }
                else if (depositEvent.EventType == "RELEASED" &&
                         (depositEvent.Amount != 0m ||
                          depositEvent.PaymentTransactionId is not null ||
                          depositEvent.DepositApplicationId is not null))
                {
                    hasSourceMismatch = true;
                }
            }

            var expectedStatus = receiptsTotal == 0m
                ? "OPEN"
                : expectedHeld == 0m
                    ? "CLOSED"
                    : applicationsTotal > 0m || refundsTotal > 0m || forfeituresTotal > 0m
                        ? "PARTIALLY_DISPOSED"
                        : receiptsTotal < deposit.TargetAmount
                            ? "PARTIALLY_FUNDED"
                            : "HELD";
            var observedHeld = decimal.Round(deposit.AvailableHeld, 2);
            expectedHeld = decimal.Round(expectedHeld, 2);
            if (expectedHeld != observedHeld || expectedHeld < 0m ||
                deposit.Status != expectedStatus || hasSourceMismatch)
            {
                findings.Add(new FinancialReconciliationFindingRecord
                {
                    CompanyId = companyId,
                    ShopId = shopId,
                    CheckCode = "SERVICE_DEPOSIT_LIABILITY_MISMATCH",
                    Severity = "ERROR",
                    AggregateType = "SERVICE_DEPOSIT",
                    AggregateId = deposit.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    ExpectedAmount = expectedHeld,
                    ObservedAmount = observedHeld,
                    CurrencyCode = deposit.CurrencyCode,
                    Message = $"Service Deposit #{deposit.Id} has AvailableHeld {observedHeld:0.00} {deposit.CurrencyCode}; the ledger-derived liability is {expectedHeld:0.00} {deposit.CurrencyCode}. Source integrity or status mismatch: {hasSourceMismatch || deposit.Status != expectedStatus}.",
                    SourceReferencesJson = JsonSerializer.Serialize(
                        new[] { new ReconciliationReference("SERVICE_DEPOSIT", deposit.Id) }
                            .Concat(paymentsForDeposit.Select(item =>
                                new ReconciliationReference("PAYMENT_TRANSACTION", item.Id)))
                            .Concat(applicationsForDeposit.Select(item =>
                                new ReconciliationReference("DEPOSIT_APPLICATION", item.Id)))
                            .Concat(eventsForDeposit.Select(item =>
                                new ReconciliationReference("SERVICE_DEPOSIT_EVENT", item.Id))),
                        JsonSerializerOptions.Web),
                    CreatedAt = now
                });
            }
        }

        var saleIds = await db.Sales.AsNoTracking()
            .Where(sale => sale.CompanyId == companyId && sale.ShopId == shopId)
            .Select(sale => sale.Id)
            .ToArrayAsync(cancellationToken);
        var saleSnapshots = saleIds.Length == 0
            ? new List<SaleSnapshot>()
            : await db.Sales.AsNoTracking()
                .Where(sale => saleIds.Contains(sale.Id) && sale.CompanyId == companyId)
                .Select(sale => new SaleSnapshot(sale.Id, sale.Total))
                .ToListAsync(cancellationToken);
        var saleItems = saleIds.Length == 0
            ? new List<SaleItemSnapshot>()
            : await db.SaleItems.AsNoTracking()
                .Where(item => item.CompanyId == companyId && saleIds.Contains(item.SaleId))
                .Select(item => new SaleItemSnapshot(item.Id, item.SaleId, item.CatalogItemId, item.Quantity, item.ItemKindSnapshot))
                .ToListAsync(cancellationToken);
        var saleConsumptionMovements = saleIds.Length == 0
            ? new List<SaleConsumptionSnapshot>()
            : await db.InventoryMovements.AsNoTracking()
                .Where(movement => movement.CompanyId == companyId && movement.SaleId.HasValue &&
                    saleIds.Contains(movement.SaleId.Value) && movement.MovementKind == "SALE_CONSUMPTION")
                .Select(movement => new SaleConsumptionSnapshot(movement.Id, movement.SaleId!.Value,
                    movement.SaleItemId, movement.ShopId, movement.ProductCatalogItemId, movement.QuantityDelta))
                .ToListAsync(cancellationToken);
        var settledSalePayments = saleIds.Length == 0
            ? new List<ReconciliationSource>()
            : await db.PaymentTransactions.AsNoTracking()
                .Where(payment => payment.CompanyId == companyId && payment.SaleId.HasValue &&
                    saleIds.Contains(payment.SaleId.Value) && payment.Kind == "PAYMENT" && payment.Status == "SETTLED")
                .Select(payment => new ReconciliationSource(payment.Id, payment.SaleId!.Value, payment.AmountApplied))
                .ToListAsync(cancellationToken);
        var salePaymentsBySale = settledSalePayments.GroupBy(payment => payment.ServiceOrderId)
            .ToDictionary(group => group.Key, group => group.ToArray());
        var saleItemsBySale = saleItems.GroupBy(item => item.SaleId)
            .ToDictionary(group => group.Key, group => group.ToArray());

        foreach (var sale in saleSnapshots)
        {
            var salePayments = salePaymentsBySale.GetValueOrDefault(sale.Id) ?? [];
            var fullySettled = sale.Total > 0m && salePayments.Sum(payment => payment.AmountApplied) >= sale.Total;
            var saleItemsForSale = saleItemsBySale.GetValueOrDefault(sale.Id) ?? [];
            var productItems = saleItemsForSale.Where(item => item.ItemKindSnapshot == "PRODUCT").ToArray();
            var productItemIds = productItems.Select(item => item.Id).ToHashSet();
            var movementsForSale = saleConsumptionMovements.Where(movement => movement.SaleId == sale.Id).ToArray();

            foreach (var item in productItems)
            {
                var itemMovements = movementsForSale.Where(movement => movement.SaleItemId == item.Id).ToArray();
                var expectedQuantity = fullySettled ? item.Quantity : 0;
                var observedQuantity = itemMovements.Where(movement => movement.QuantityDelta < 0)
                    .Sum(movement => -(long)movement.QuantityDelta);
                var issues = new List<string>();
                if (itemMovements.Any(movement => movement.ShopId != shopId ||
                    movement.ProductCatalogItemId != item.CatalogItemId))
                    issues.Add("consumption movement Shop or Product does not match the SaleItem");
                if (itemMovements.Any(movement => movement.QuantityDelta >= 0))
                    issues.Add("consumption movement does not reduce stock");
                if (observedQuantity != expectedQuantity)
                    issues.Add(fullySettled
                        ? "consumed quantity does not equal the fully settled SaleItem quantity"
                        : "stock was consumed before the Sale was fully settled");
                if (issues.Count == 0) continue;

                var sources = new List<ReconciliationReference>
                {
                    new("SALE", sale.Id), new("SALE_ITEM", item.Id)
                };
                sources.AddRange(salePayments.Select(payment => new ReconciliationReference("PAYMENT_TRANSACTION", payment.Id)));
                sources.AddRange(itemMovements.Select(movement => new ReconciliationReference("INVENTORY_MOVEMENT", movement.Id)));
                findings.Add(new FinancialReconciliationFindingRecord
                {
                    CompanyId = companyId,
                    ShopId = shopId,
                    CheckCode = "SALE_SETTLEMENT_STOCK_MISMATCH",
                    Severity = "ERROR",
                    AggregateType = "SALE_ITEM",
                    AggregateId = item.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    ExpectedQuantity = expectedQuantity,
                    ObservedQuantity = observedQuantity,
                    CurrencyCode = null,
                    Message = $"Sale #{sale.Id}, item #{item.Id}: expected stock consumption {expectedQuantity}; observed {observedQuantity}. {string.Join("; ", issues.Distinct())}.",
                    SourceReferencesJson = JsonSerializer.Serialize(sources, JsonSerializerOptions.Web),
                    CreatedAt = now
                });
            }

            var unassigned = movementsForSale.Where(movement => !movement.SaleItemId.HasValue ||
                !productItemIds.Contains(movement.SaleItemId.Value)).ToArray();
            if (unassigned.Length > 0)
            {
                var observedQuantity = unassigned.Where(movement => movement.QuantityDelta < 0)
                    .Sum(movement => -(long)movement.QuantityDelta);
                var sources = new List<ReconciliationReference> { new("SALE", sale.Id) };
                sources.AddRange(unassigned.Select(movement => new ReconciliationReference("INVENTORY_MOVEMENT", movement.Id)));
                findings.Add(new FinancialReconciliationFindingRecord
                {
                    CompanyId = companyId,
                    ShopId = shopId,
                    CheckCode = "SALE_SETTLEMENT_STOCK_MISMATCH",
                    Severity = "ERROR",
                    AggregateType = "SALE",
                    AggregateId = sale.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    ExpectedQuantity = 0,
                    ObservedQuantity = observedQuantity,
                    CurrencyCode = null,
                    Message = $"Sale #{sale.Id} has {unassigned.Length} SALE_CONSUMPTION movement(s) that do not reference a Product SaleItem.",
                    SourceReferencesJson = JsonSerializer.Serialize(sources, JsonSerializerOptions.Web),
                    CreatedAt = now
                });
            }
        }

        var scopedPayments = await db.PaymentTransactions.AsNoTracking()
            .Where(payment => payment.CompanyId == companyId &&
                (payment.ShopId == shopId ||
                 (payment.ServiceOrderId.HasValue && orderIds.Contains(payment.ServiceOrderId.Value)) ||
                 (payment.ServiceDepositId.HasValue && depositIds.Contains(payment.ServiceDepositId.Value)) ||
                 (payment.SaleId.HasValue && saleIds.Contains(payment.SaleId.Value))))
            .Select(payment => new PaymentSnapshot(
                payment.Id, payment.ShopId, payment.SaleId, payment.ServiceOrderId,
                payment.ServiceDepositId, payment.Kind, payment.Status, payment.CurrencyCode,
                payment.AmountApplied, payment.CashRoundingAdjustment,
                payment.OriginalTransactionId, payment.SettledAt))
            .ToListAsync(cancellationToken);
        var scopedPaymentIds = scopedPayments.Select(payment => payment.Id).ToArray();
        var originalTransactionIds = scopedPayments
            .Where(payment => payment.Kind is "PAYMENT" or "DEPOSIT_RECEIPT")
            .Select(payment => payment.Id)
            .Concat(scopedPayments.Where(payment => payment.OriginalTransactionId.HasValue)
                .Select(payment => payment.OriginalTransactionId!.Value))
            .Distinct()
            .ToArray();
        var originalAllocationIds = originalTransactionIds.Length == 0
            ? Array.Empty<long>()
            : await db.PaymentAllocations.AsNoTracking()
                .Where(allocation => originalTransactionIds.Contains(allocation.PaymentTransactionId) &&
                                     allocation.OriginalPaymentAllocationId == null)
                .Select(allocation => allocation.Id)
                .ToArrayAsync(cancellationToken);
        var refundsByHeader = originalTransactionIds.Length == 0
            ? Array.Empty<long>()
            : await db.PaymentTransactions.AsNoTracking()
                .Where(payment => payment.CompanyId == companyId &&
                                  payment.OriginalTransactionId.HasValue &&
                                  originalTransactionIds.Contains(payment.OriginalTransactionId.Value) &&
                                  (payment.Kind == "REFUND" || payment.Kind == "DEPOSIT_REFUND"))
                .Select(payment => payment.Id)
                .ToArrayAsync(cancellationToken);
        var refundsByAllocation = originalAllocationIds.Length == 0
            ? Array.Empty<long>()
            : await db.PaymentAllocations.AsNoTracking()
                .Where(allocation => allocation.OriginalPaymentAllocationId.HasValue &&
                                     originalAllocationIds.Contains(allocation.OriginalPaymentAllocationId.Value))
                .Select(allocation => allocation.PaymentTransactionId)
                .Distinct()
                .ToArrayAsync(cancellationToken);
        var relevantPaymentIds = scopedPaymentIds
            .Concat(originalTransactionIds)
            .Concat(refundsByHeader)
            .Concat(refundsByAllocation)
            .Distinct()
            .ToArray();
        var paymentRows = relevantPaymentIds.Length == 0
            ? new List<PaymentSnapshot>()
            : await db.PaymentTransactions.AsNoTracking()
                .Where(payment => payment.CompanyId == companyId && relevantPaymentIds.Contains(payment.Id))
                .Select(payment => new PaymentSnapshot(
                    payment.Id, payment.ShopId, payment.SaleId, payment.ServiceOrderId,
                    payment.ServiceDepositId, payment.Kind, payment.Status, payment.CurrencyCode,
                    payment.AmountApplied, payment.CashRoundingAdjustment,
                    payment.OriginalTransactionId, payment.SettledAt))
                .ToListAsync(cancellationToken);
        var allocationRows = relevantPaymentIds.Length == 0
            ? new List<AllocationSnapshot>()
            : await (
                from allocation in db.PaymentAllocations.AsNoTracking()
                join method in db.PaymentMethods.AsNoTracking()
                    on allocation.PaymentMethodId equals method.Id
                where relevantPaymentIds.Contains(allocation.PaymentTransactionId)
                select new AllocationSnapshot(
                    allocation.Id, allocation.PaymentTransactionId, method.Code,
                    allocation.AmountApplied, allocation.AmountTendered, allocation.ChangeAmount,
                    allocation.CashPaidOut, allocation.CardRefundedAmount,
                    allocation.OriginalPaymentAllocationId, allocation.ProviderReference))
                .ToListAsync(cancellationToken);
        var paymentsById = paymentRows.ToDictionary(payment => payment.Id);
        var allocationsByPayment = allocationRows.GroupBy(allocation => allocation.PaymentTransactionId)
            .ToDictionary(group => group.Key, group => group.ToArray());
        var allocationsById = allocationRows.ToDictionary(allocation => allocation.Id);

        foreach (var payment in paymentRows)
        {
            var paymentAllocations = allocationsByPayment.GetValueOrDefault(payment.Id) ?? [];
            var allocationTotal = paymentAllocations.Sum(allocation => allocation.AmountApplied);
            var issues = new List<string>();
            if (payment.AmountApplied <= 0m || allocationTotal != payment.AmountApplied)
                issues.Add("transaction amount does not equal its allocation total");
            if (payment.CurrencyCode != "EUR")
                issues.Add("transaction currency is not EUR");
            if ((payment.Status is "SETTLED" or "REVERSED") != payment.SettledAt.HasValue)
                issues.Add("settlement timestamp does not match transaction status");

            var isRefund = payment.Kind is "REFUND" or "DEPOSIT_REFUND";
            if (!isRefund && payment.OriginalTransactionId.HasValue)
                issues.Add("non-refund transaction has an original transaction reference");
            if (isRefund)
            {
                if (!payment.OriginalTransactionId.HasValue ||
                    !paymentsById.TryGetValue(payment.OriginalTransactionId.Value, out var original))
                {
                    issues.Add("refund original transaction is missing");
                }
                else
                {
                    var expectedOriginalKind = payment.Kind == "REFUND" ? "PAYMENT" : "DEPOSIT_RECEIPT";
                    var targetMatches = payment.Kind == "REFUND"
                        ? original.SaleId == payment.SaleId &&
                          original.ServiceOrderId == payment.ServiceOrderId &&
                          payment.ServiceDepositId is null
                        : original.ServiceDepositId == payment.ServiceDepositId &&
                          payment.SaleId is null && payment.ServiceOrderId is null;
                    if (original.Kind != expectedOriginalKind || original.Status != "SETTLED" ||
                        original.CurrencyCode != payment.CurrencyCode || !targetMatches)
                        issues.Add("refund original transaction kind, status, target or currency is inconsistent");
                }

                foreach (var allocation in paymentAllocations)
                {
                    if (!allocation.OriginalPaymentAllocationId.HasValue ||
                        !allocationsById.TryGetValue(allocation.OriginalPaymentAllocationId.Value, out var originalAllocation))
                    {
                        issues.Add("refund allocation does not reference an original tender allocation");
                        continue;
                    }

                    if (originalAllocation.PaymentTransactionId != payment.OriginalTransactionId ||
                        originalAllocation.MethodCode != allocation.MethodCode)
                        issues.Add("refund allocation does not match its original transaction and tender");

                    if (allocation.AmountTendered.HasValue || allocation.ChangeAmount.HasValue)
                        issues.Add("refund allocation contains incoming tender or change values");
                    if (payment.Status is "PENDING" or "FAILED" or "VOIDED")
                    {
                        if (allocation.CashPaidOut.HasValue || allocation.CardRefundedAmount.HasValue)
                            issues.Add("unsettled refund contains an actual payout");
                    }
                    else if (payment.Status is "SETTLED" or "REVERSED")
                    {
                        if (allocation.MethodCode == "CASH" &&
                            (allocation.CashPaidOut != allocation.AmountApplied ||
                             allocation.CardRefundedAmount.HasValue))
                            issues.Add("settled cash refund payout does not equal its allocation");
                        else if (allocation.MethodCode == "CARD" &&
                                 (allocation.CardRefundedAmount != allocation.AmountApplied ||
                                  allocation.CashPaidOut.HasValue ||
                                  string.IsNullOrWhiteSpace(allocation.ProviderReference)))
                            issues.Add("settled card refund payout or provider reference is invalid");
                    }
                }

                if (payment.CashRoundingAdjustment != 0m)
                    issues.Add("refund transaction contains a cash rounding adjustment");
            }
            else
            {
                if (paymentAllocations.Any(allocation =>
                        allocation.OriginalPaymentAllocationId.HasValue ||
                        allocation.CashPaidOut.HasValue ||
                        allocation.CardRefundedAmount.HasValue))
                    issues.Add("incoming payment allocation contains refund-only fields");

                var cashAllocations = paymentAllocations
                    .Where(allocation => allocation.MethodCode == "CASH").ToArray();
                var cardAllocations = paymentAllocations
                    .Where(allocation => allocation.MethodCode == "CARD").ToArray();
                if (paymentAllocations.Any(allocation =>
                        allocation.MethodCode is not ("CASH" or "CARD")))
                    issues.Add("transaction contains an unsupported tender method");
                if (cashAllocations.Any(allocation =>
                        !allocation.AmountTendered.HasValue ||
                        !allocation.ChangeAmount.HasValue ||
                        allocation.AmountTendered < allocation.ChangeAmount ||
                        allocation.ChangeAmount < 0m))
                    issues.Add("cash tender or change values are invalid");
                if (cardAllocations.Any(allocation =>
                        allocation.AmountTendered.HasValue || allocation.ChangeAmount.HasValue))
                    issues.Add("card allocation contains cash tender or change values");
                if (payment.Status == "SETTLED" &&
                    cardAllocations.Any(allocation => string.IsNullOrWhiteSpace(allocation.ProviderReference)))
                    issues.Add("settled card allocation has no provider reference");
                if (paymentAllocations.Any(allocation => allocation.AmountApplied <= 0m))
                    issues.Add("payment allocation amount is not positive");

                var cashReceived = cashAllocations.Sum(allocation =>
                    (allocation.AmountTendered ?? 0m) - (allocation.ChangeAmount ?? 0m));
                var cashApplied = cashAllocations.Sum(allocation => allocation.AmountApplied);
                if (cashAllocations.Length == paymentAllocations.Length && cashAllocations.Length > 0)
                {
                    if (cashReceived != payment.AmountApplied + payment.CashRoundingAdjustment)
                        issues.Add("cash tender and rounding adjustment do not reconcile");
                }
                else if (payment.CashRoundingAdjustment != 0m || cashReceived != cashApplied)
                {
                    issues.Add("mixed-tender cash amount does not reconcile");
                }
            }

            if (issues.Count > 0)
            {
                var sourceReferences = new List<ReconciliationReference>
                {
                    new("PAYMENT_TRANSACTION", payment.Id)
                };
                if (payment.OriginalTransactionId.HasValue)
                    sourceReferences.Add(new ReconciliationReference(
                        "PAYMENT_TRANSACTION", payment.OriginalTransactionId.Value));
                sourceReferences.AddRange(paymentAllocations.Select(allocation =>
                    new ReconciliationReference("PAYMENT_ALLOCATION", allocation.Id)));
                findings.Add(new FinancialReconciliationFindingRecord
                {
                    CompanyId = companyId,
                    ShopId = shopId,
                    CheckCode = "PAYMENT_TRANSACTION_INTEGRITY_MISMATCH",
                    Severity = "ERROR",
                    AggregateType = "PAYMENT_TRANSACTION",
                    AggregateId = payment.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    ExpectedAmount = allocationTotal,
                    ObservedAmount = payment.AmountApplied,
                    CurrencyCode = payment.CurrencyCode,
                    Message = $"Payment Transaction #{payment.Id} failed integrity checks: {string.Join("; ", issues.Distinct())}.",
                    SourceReferencesJson = JsonSerializer.Serialize(sourceReferences, JsonSerializerOptions.Web),
                    CreatedAt = now
                });
            }
        }

        foreach (var originalAllocationId in originalAllocationIds)
        {
            if (!allocationsById.TryGetValue(originalAllocationId, out var originalAllocation) ||
                !paymentsById.TryGetValue(originalAllocation.PaymentTransactionId, out var originalPayment))
                continue;

            var capacity = originalAllocation.MethodCode == "CASH"
                ? (originalAllocation.AmountTendered ?? 0m) - (originalAllocation.ChangeAmount ?? 0m)
                : originalAllocation.AmountApplied;
            var refundAllocations = allocationRows
                .Where(allocation => allocation.OriginalPaymentAllocationId == originalAllocationId)
                .ToArray();
            var reserved = refundAllocations
                .Where(allocation =>
                    paymentsById.TryGetValue(allocation.PaymentTransactionId, out var refundPayment) &&
                    (refundPayment.Kind is "REFUND" or "DEPOSIT_REFUND") &&
                    (refundPayment.Status is "PENDING" or "SETTLED" or "REVERSED"))
                .Sum(allocation => allocation.AmountApplied);
            if (reserved > capacity)
            {
                var sourceReferences = new List<ReconciliationReference>
                {
                    new("PAYMENT_TRANSACTION", originalPayment.Id),
                    new("PAYMENT_ALLOCATION", originalAllocationId)
                };
                sourceReferences.AddRange(refundAllocations.Select(allocation =>
                    new ReconciliationReference("PAYMENT_ALLOCATION", allocation.Id)));
                sourceReferences.AddRange(refundAllocations
                    .Select(allocation => allocation.PaymentTransactionId)
                    .Distinct()
                    .Where(paymentsById.ContainsKey)
                    .Select(id => new ReconciliationReference("PAYMENT_TRANSACTION", id)));
                findings.Add(new FinancialReconciliationFindingRecord
                {
                    CompanyId = companyId,
                    ShopId = shopId,
                    CheckCode = "PAYMENT_REFUND_CAPACITY_EXCEEDED",
                    Severity = "ERROR",
                    AggregateType = "PAYMENT_ALLOCATION",
                    AggregateId = originalAllocationId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    ExpectedAmount = capacity,
                    ObservedAmount = reserved,
                    CurrencyCode = originalPayment.CurrencyCode,
                    Message = $"Refunds reserved {reserved:0.00} {originalPayment.CurrencyCode} against original allocation #{originalAllocationId}, exceeding its refundable capacity of {capacity:0.00}.",
                    SourceReferencesJson = JsonSerializer.Serialize(sourceReferences, JsonSerializerOptions.Web),
                    CreatedAt = now
                });
            }
        }

        var closedCashDrawers = await db.DailyClosings.AsNoTracking()
            .Where(closing =>
                closing.CompanyId == companyId &&
                closing.ShopId == shopId &&
                closing.Status == "CLOSED")
            .OrderBy(closing => closing.BusinessDate)
            .ThenBy(closing => closing.Id)
            .ToListAsync(cancellationToken);

        foreach (var closing in closedCashDrawers)
        {
            var localStart = closing.BusinessDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
            var localEnd = closing.BusinessDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
            var utcStart = TimeZoneInfo.ConvertTimeToUtc(localStart, timeZone);
            var utcEnd = TimeZoneInfo.ConvertTimeToUtc(localEnd, timeZone);

            var cashAllocations = await (
                from payment in db.PaymentTransactions.AsNoTracking()
                join allocation in db.PaymentAllocations.AsNoTracking()
                    on payment.Id equals allocation.PaymentTransactionId
                join method in db.PaymentMethods.AsNoTracking()
                    on allocation.PaymentMethodId equals method.Id
                where payment.CompanyId == companyId &&
                      payment.ShopId == shopId &&
                      payment.Status == "SETTLED" &&
                      payment.SettledAt >= utcStart &&
                      payment.SettledAt < utcEnd &&
                      method.Code == "CASH" &&
                      (payment.Kind == "PAYMENT" ||
                       payment.Kind == "DEPOSIT_RECEIPT" ||
                       payment.Kind == "REFUND" ||
                       payment.Kind == "DEPOSIT_REFUND")
                select new
                {
                    PaymentId = payment.Id,
                    AllocationId = allocation.Id,
                    payment.Kind,
                    allocation.AmountTendered,
                    allocation.ChangeAmount,
                    allocation.CashPaidOut
                }).ToListAsync(cancellationToken);

            var incomingCash = cashAllocations
                .Where(item => item.Kind is "PAYMENT" or "DEPOSIT_RECEIPT")
                .Sum(item => (item.AmountTendered ?? 0m) - (item.ChangeAmount ?? 0m));
            var refundedCash = cashAllocations
                .Where(item => item.Kind is "REFUND" or "DEPOSIT_REFUND")
                .Sum(item => item.CashPaidOut ?? 0m);

            var movements = await db.CashMovements.AsNoTracking()
                .Where(item =>
                    item.CompanyId == companyId &&
                    item.ShopId == shopId &&
                    item.DailyClosingId == closing.Id)
                .Select(item => new { item.Id, item.MovementType, item.Amount })
                .ToListAsync(cancellationToken);
            var cashIn = movements
                .Where(item => item.MovementType == "CASH_IN")
                .Sum(item => item.Amount);
            var cashOut = movements
                .Where(item => item.MovementType is "CASH_OUT" or "SAFE_DROP")
                .Sum(item => item.Amount);
            var ledgerExpectedCash = closing.OpeningFloat + incomingCash + cashIn - cashOut - refundedCash;

            var cashCounts = await db.DailyClosingCashCounts.AsNoTracking()
                .Where(item =>
                    item.CompanyId == companyId &&
                    item.ShopId == shopId &&
                    item.DailyClosingId == closing.Id)
                .Select(item => new { item.Id, item.Subtotal })
                .ToListAsync(cancellationToken);
            var denominationTotal = cashCounts.Sum(item => item.Subtotal);

            var issues = new List<string>();
            if (closing.ExpectedCash != ledgerExpectedCash)
                issues.Add("persisted expected cash differs from the cash ledger");
            if (closing.CountedCash != denominationTotal)
                issues.Add("counted cash differs from the denomination total");
            if (closing.ExpectedCash.HasValue && closing.CountedCash.HasValue &&
                closing.CashVariance != closing.CountedCash.Value - closing.ExpectedCash.Value)
                issues.Add("cash variance differs from counted cash minus expected cash");

            if (issues.Count == 0)
                continue;

            var sourceReferences = new List<ReconciliationReference>
            {
                new("DAILY_CLOSING", closing.Id)
            };
            sourceReferences.AddRange(cashAllocations.Select(item =>
                new ReconciliationReference("PAYMENT_TRANSACTION", item.PaymentId)));
            sourceReferences.AddRange(cashAllocations.Select(item =>
                new ReconciliationReference("PAYMENT_ALLOCATION", item.AllocationId)));
            sourceReferences.AddRange(movements.Select(item =>
                new ReconciliationReference("CASH_MOVEMENT", item.Id)));
            sourceReferences.AddRange(cashCounts.Select(item =>
                new ReconciliationReference("DAILY_CLOSING_CASH_COUNT", item.Id)));

            findings.Add(new FinancialReconciliationFindingRecord
            {
                CompanyId = companyId,
                ShopId = shopId,
                CheckCode = "DAILY_CASH_CLOSING_MISMATCH",
                Severity = "ERROR",
                AggregateType = "DAILY_CLOSING",
                AggregateId = closing.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ExpectedAmount = ledgerExpectedCash,
                ObservedAmount = closing.ExpectedCash ?? 0m,
                CurrencyCode = closing.CurrencyCode,
                Message = $"Daily cash closing for {closing.BusinessDate:yyyy-MM-dd} failed reconciliation: {string.Join("; ", issues)}.",
                SourceReferencesJson = JsonSerializer.Serialize(sourceReferences, JsonSerializerOptions.Web),
                CreatedAt = now
            });
        }

        var run = new FinancialReconciliationRunRecord
        {
            CompanyId = companyId,
            ShopId = shopId,
            BusinessDate = businessDate,
            Trigger = "MANUAL",
            InitiatorType = "EMPLOYEE",
            InitiatedByEmployeeId = actor.EmployeeId,
            CheckSetVersion = CheckSetVersion,
            Status = "RUNNING",
            StartedAt = now,
            ScopeJson = JsonSerializer.Serialize(new
            {
                aggregateType = "FINANCIAL",
                checkCodes = new[]
                {
                    "SERVICE_ORDER_BALANCE_MISMATCH",
                    "SERVICE_DEPOSIT_LIABILITY_MISMATCH",
                    "PAYMENT_TRANSACTION_INTEGRITY_MISMATCH",
                    "PAYMENT_REFUND_CAPACITY_EXCEEDED",
                    "DAILY_CASH_CLOSING_MISMATCH",
                    "SALE_SETTLEMENT_STOCK_MISMATCH"
                }
            })
        };
        db.FinancialReconciliationRuns.Add(run);
        await db.SaveChangesAsync(cancellationToken);

        foreach (var finding in findings)
            finding.RunId = run.Id;
        db.FinancialReconciliationFindings.AddRange(findings);

        var completedAt = timeProvider.GetUtcNow().UtcDateTime;
        run.Status = findings.Count == 0 ? "PASSED" : "FAILED";
        run.CompletedAt = completedAt;
        run.ErrorCount = findings.Count;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new FinancialReconciliationRunDto(
            run.Id, run.BusinessDate, run.Trigger, run.Status, run.StartedAt, completedAt,
            run.ErrorCount,
            findings.Select(finding => new FinancialReconciliationFindingDto(
                finding.CheckCode, finding.Severity, finding.AggregateType, finding.AggregateId,
                finding.ExpectedAmount, finding.ObservedAmount,
                finding.ExpectedQuantity, finding.ObservedQuantity,
                finding.CurrencyCode, finding.Message)).ToArray());
    }
}
