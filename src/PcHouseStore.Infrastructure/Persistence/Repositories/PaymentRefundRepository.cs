using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;
using PcHouseStore.Application.Finance.Refunds;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.History;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class PaymentRefundRepository(
    PcHouseStoreDbContext db,
    IShopSessionContext shopSession,
    IServiceOrderHistoryRepository historyRepository,
    TimeProvider timeProvider) : IPaymentRefundRepository
{
    private const string CreateOperation = "PAYMENT_REFUND_CREATE";
    private const string SettleOperation = "PAYMENT_REFUND_SETTLE";
    private const string ResourceType = "PaymentTransaction";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<PaymentRefundDto> CreatePendingAsync(
        CreatePaymentRefundCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            await SetTransactionTimeoutsAsync(cancellationToken);
            await EnsureActiveShopAsync(cancellationToken);

            var targetKind = command.TargetKind.Trim().ToUpperInvariant();
            var target = await LockTargetAsync(targetKind, command.TargetId, cancellationToken);
            var original = await LockOriginalTransactionAsync(command.OriginalPaymentTransactionId, cancellationToken);
            var allocations = command.Allocations!.OrderBy(item => item.OriginalPaymentAllocationId).ToArray();
            var reason = command.Reason.Trim();
            var hash = CalculateRequestHash(new
            {
                targetKind,
                command.TargetId,
                command.OriginalPaymentTransactionId,
                allocations,
                reason
            });
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var claim = await ClaimIdempotencyAsync(
                CreateOperation,
                original.Id,
                command.IdempotencyKey,
                hash,
                now,
                cancellationToken);
            if (claim is IdempotencyReplay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return JsonSerializer.Deserialize<PaymentRefundDto>(replay.ResponseBody, JsonOptions)
                    ?? throw new InvalidOperationException("The stored payment refund response is invalid.");
            }

            EnsureTargetInActiveShop(target);
            ValidateTargetEligibility(target, targetKind);
            ValidateOriginalTransaction(original, targetKind, target.Id, targetKind == "SERVICE_DEPOSIT" ? "DEPOSIT_RECEIPT" : "PAYMENT");
            var originalAllocations = await LockOriginalAllocationsAsync(original.Id, cancellationToken);
            var originalById = originalAllocations.ToDictionary(item => item.Id);
            var paymentMethods = await db.PaymentMethods.AsNoTracking()
                .ToDictionaryAsync(item => item.Id, item => item.Code, cancellationToken);

            decimal amount = 0m;
            foreach (var request in allocations)
            {
                if (!originalById.TryGetValue(request.OriginalPaymentAllocationId, out var originalAllocation))
                    throw new PaymentRefundException(
                        "original_allocation_not_found",
                        "Every refund line must reference an allocation from the original settled transaction.",
                        422);

                var reserved = await GetReservedRefundAmountAsync(originalAllocation.Id, cancellationToken);
                var methodCode = paymentMethods[originalAllocation.PaymentMethodId];
                var refundableAmount = methodCode == "CASH"
                    ? originalAllocation.AmountTendered!.Value - originalAllocation.ChangeAmount!.Value
                    : originalAllocation.AmountApplied;
                var remaining = refundableAmount - reserved;
                if (request.AmountApplied > remaining)
                    throw new PaymentRefundException(
                        "refund_exceeds_original_allocation",
                        $"The requested refund exceeds the remaining refundable capacity for original allocation {originalAllocation.Id}.",
                        409);
                amount = checked(amount + request.AmountApplied);
            }

            if (targetKind == "SERVICE_DEPOSIT")
            {
                var deposit = target.Deposit!;
                var held = await GetDepositHeldStateAsync(deposit, cancellationToken);
                var pendingRefunds = await db.PaymentTransactions.AsNoTracking()
                    .Where(item => item.ServiceDepositId == deposit.Id &&
                                   item.Kind == "DEPOSIT_REFUND" &&
                                   item.Status == "PENDING")
                    .SumAsync(item => (decimal?)item.AmountApplied, cancellationToken) ?? 0m;
                if (amount > deposit.AvailableHeld - pendingRefunds)
                    throw new PaymentRefundException(
                        "deposit_refund_exceeds_held_balance",
                        "The refund exceeds the deposit's un-applied held balance after existing pending refund reservations.",
                        409);
                if (held != deposit.AvailableHeld)
                    throw new PaymentRefundException(
                        "deposit_projection_mismatch",
                        "The stored deposit held balance does not match its immutable financial events.",
                        409);
            }

            var payment = new PaymentTransactionRecord
            {
                CompanyId = shopSession.CompanyId,
                ShopId = shopSession.ShopId,
                EmployeeId = actor.EmployeeId,
                SaleId = targetKind == "SALE" ? target.Sale?.Id : null,
                ServiceOrderId = targetKind == "SERVICE_ORDER" ? target.ServiceOrder?.Id : null,
                ServiceDepositId = targetKind == "SERVICE_DEPOSIT" ? target.Deposit?.Id : null,
                Kind = targetKind == "SERVICE_DEPOSIT" ? "DEPOSIT_REFUND" : "REFUND",
                AmountApplied = amount,
                CurrencyCode = original.CurrencyCode,
                CashRoundingAdjustment = 0m,
                OriginalTransactionId = original.Id,
                Status = "PENDING",
                Reason = reason,
                CreatedAt = now
            };
            db.PaymentTransactions.Add(payment);
            await db.SaveChangesAsync(cancellationToken);

            foreach (var request in allocations)
            {
                var originalAllocation = originalById[request.OriginalPaymentAllocationId];
                db.PaymentAllocations.Add(new PaymentAllocationRecord
                {
                    PaymentTransactionId = payment.Id,
                    PaymentMethodId = originalAllocation.PaymentMethodId,
                    AmountApplied = request.AmountApplied,
                    OriginalPaymentAllocationId = originalAllocation.Id,
                    MetadataJson = "{}"
                });
            }
            await db.SaveChangesAsync(cancellationToken);

            await AppendRefundAuditAsync(
                target,
                payment,
                actor,
                targetKind == "SERVICE_DEPOSIT" ? "DEPOSIT_REFUND_PENDING" : "PAYMENT_REFUND_PENDING",
                $"Refund request of {amount.ToString("0.00", CultureInfo.InvariantCulture)} EUR recorded as PENDING. Reason: {reason}",
                now,
                cancellationToken);
            await db.SaveChangesAsync(cancellationToken);

            var response = await ToDtoAsync(payment, cancellationToken);
            await CompleteIdempotencyAsync(
                CreateOperation, original.Id, command.IdempotencyKey,
                JsonSerializer.Serialize(response, JsonOptions), now, 201, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }
        catch (PaymentRefundException)
        {
            db.ChangeTracker.Clear();
            throw;
        }
        catch (OverflowException exception)
        {
            db.ChangeTracker.Clear();
            throw new PaymentRefundException("refund_amount_out_of_range", "The refund amount is outside the supported range.", 422, innerException: exception);
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014" or "23505" or "23514")
        {
            db.ChangeTracker.Clear();
            throw new PaymentRefundException(
                "refund_conflict",
                "The refund conflicts with another financial operation or a database integrity rule. Refresh the target and retry with the same Idempotency-Key.",
                409,
                innerException: exception);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task<PaymentRefundDto> SettleAsync(
        SettlePaymentRefundCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            await SetTransactionTimeoutsAsync(cancellationToken);
            await EnsureActiveShopAsync(cancellationToken);

            var preliminary = await db.PaymentTransactions.AsNoTracking()
                .SingleOrDefaultAsync(item =>
                    item.Id == command.RefundTransactionId &&
                    item.CompanyId == shopSession.CompanyId &&
                    item.ShopId == shopSession.ShopId,
                    cancellationToken);
            if (preliminary is null || preliminary.Kind is not ("REFUND" or "DEPOSIT_REFUND"))
                throw new PaymentRefundException("refund_not_found", "The pending refund was not found in the active Shop.", 404);

            var targetKind = preliminary.Kind == "DEPOSIT_REFUND"
                ? "SERVICE_DEPOSIT"
                : preliminary.SaleId.HasValue ? "SALE" : "SERVICE_ORDER";
            var targetId = preliminary.SaleId ?? preliminary.ServiceOrderId ?? preliminary.ServiceDepositId
                ?? throw new PaymentRefundException("refund_target_invalid", "The refund target is invalid.", 409);
            var target = await LockTargetAsync(targetKind, targetId, cancellationToken);
            var payment = await LockRefundTransactionAsync(command.RefundTransactionId, cancellationToken);

            var settlementLines = command.Allocations!.OrderBy(item => item.RefundAllocationId).ToArray();
            var hash = CalculateRequestHash(new
            {
                payment.Id,
                allocations = settlementLines
            });
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var claim = await ClaimIdempotencyAsync(
                SettleOperation,
                payment.Id,
                command.IdempotencyKey,
                hash,
                now,
                cancellationToken);
            if (claim is IdempotencyReplay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return JsonSerializer.Deserialize<PaymentRefundDto>(replay.ResponseBody, JsonOptions)
                    ?? throw new InvalidOperationException("The stored refund settlement response is invalid.");
            }

            EnsureTargetInActiveShop(target);
            if (payment.Status != "PENDING")
                throw new PaymentRefundException("refund_not_pending", "Only a PENDING refund can be settled.", 409);
            ValidateTargetEligibility(target, targetKind);

            if (payment.OriginalTransactionId is not long originalTransactionId)
                throw new PaymentRefundException("refund_original_missing", "The refund has no original payment transaction.", 409);
            var original = await LockOriginalTransactionAsync(originalTransactionId, cancellationToken);
            ValidateOriginalTransaction(original, targetKind, target.Id, targetKind == "SERVICE_DEPOSIT" ? "DEPOSIT_RECEIPT" : "PAYMENT");

            var refundAllocations = await db.PaymentAllocations
                .FromSqlInterpolated($"""
                    SELECT * FROM payment_allocation
                    WHERE payment_transaction_id = {payment.Id}
                    ORDER BY id
                    FOR UPDATE
                    """)
                .ToListAsync(cancellationToken);
            var settlementById = settlementLines.ToDictionary(item => item.RefundAllocationId);
            if (refundAllocations.Count != settlementLines.Length ||
                refundAllocations.Any(item => !settlementById.ContainsKey(item.Id)))
                throw new PaymentRefundException(
                    "refund_settlement_allocations_mismatch",
                    "Settlement must provide exactly one actual payout for every pending refund allocation.",
                    422);

            var originalAllocations = await LockOriginalAllocationsAsync(original.Id, cancellationToken);
            var originalById = originalAllocations.ToDictionary(item => item.Id);
            var methodCodes = await db.PaymentMethods.AsNoTracking()
                .ToDictionaryAsync(item => item.Id, item => item.Code, cancellationToken);

            foreach (var allocation in refundAllocations)
            {
                if (allocation.OriginalPaymentAllocationId is not long originalAllocationId ||
                    !originalById.TryGetValue(originalAllocationId, out var originalAllocation))
                    throw new PaymentRefundException(
                        "refund_original_allocation_missing",
                        "The refund allocation no longer references a valid original tender allocation.",
                        409);

                var methodCode = methodCodes[originalAllocation.PaymentMethodId];
                var settlement = settlementById[allocation.Id];
                if (methodCode == "CASH")
                {
                    if (settlement.CashPaidOut != allocation.AmountApplied ||
                        settlement.CardRefundedAmount is not null ||
                        !string.IsNullOrWhiteSpace(settlement.ProviderReference))
                        throw new PaymentRefundException(
                            "cash_refund_payout_mismatch",
                            "A CASH refund must record cash paid out equal to the allocation amount and cannot include a card refund reference.",
                            422);
                    allocation.CashPaidOut = settlement.CashPaidOut;
                    allocation.CardRefundedAmount = null;
                    allocation.ProviderReference = null;
                }
                else if (methodCode == "CARD")
                {
                    if (settlement.CardRefundedAmount != allocation.AmountApplied ||
                        settlement.CashPaidOut is not null ||
                        string.IsNullOrWhiteSpace(settlement.ProviderReference))
                        throw new PaymentRefundException(
                            "card_refund_payout_mismatch",
                            "A CARD refund must record the exact refunded amount and a terminal/provider reference.",
                            422);
                    allocation.CashPaidOut = null;
                    allocation.CardRefundedAmount = settlement.CardRefundedAmount;
                    allocation.ProviderReference = settlement.ProviderReference.Trim();
                }
                else
                {
                    throw new PaymentRefundException("unsupported_refund_method", "The original tender method cannot be refunded by this workflow.", 422);
                }
            }

            if (targetKind == "SERVICE_DEPOSIT")
            {
                var deposit = target.Deposit!;
                var held = await GetDepositHeldStateAsync(deposit, cancellationToken);
                if (held != deposit.AvailableHeld)
                    throw new PaymentRefundException(
                        "deposit_projection_mismatch",
                        "The stored deposit held balance does not match its immutable financial events.",
                        409);

                var pendingRefunds = await db.PaymentTransactions.AsNoTracking()
                    .Where(item => item.ServiceDepositId == deposit.Id &&
                                   item.Kind == "DEPOSIT_REFUND" &&
                                   item.Status == "PENDING")
                    .SumAsync(item => (decimal?)item.AmountApplied, cancellationToken) ?? 0m;
                var otherPending = pendingRefunds - payment.AmountApplied;
                if (otherPending < 0m || payment.AmountApplied > deposit.AvailableHeld - otherPending)
                    throw new PaymentRefundException(
                        "deposit_refund_exceeds_held_balance",
                        "The pending refund no longer fits within the deposit's available held balance.",
                        409);

                var receipts = await db.PaymentTransactions.AsNoTracking()
                    .Where(item => item.ServiceDepositId == deposit.Id &&
                                   item.Kind == "DEPOSIT_RECEIPT" &&
                                   item.Status == "SETTLED")
                    .SumAsync(item => (decimal?)item.AmountApplied, cancellationToken) ?? 0m;
                var applications = await db.DepositApplications.AsNoTracking()
                    .Where(item => item.ServiceDepositId == deposit.Id)
                    .SumAsync(item => (decimal?)item.AmountApplied, cancellationToken) ?? 0m;
                var settledRefunds = await db.PaymentTransactions.AsNoTracking()
                    .Where(item => item.ServiceDepositId == deposit.Id &&
                                   item.Kind == "DEPOSIT_REFUND" &&
                                   item.Status == "SETTLED")
                    .SumAsync(item => (decimal?)item.AmountApplied, cancellationToken) ?? 0m;
                var forfeitures = await db.ServiceDepositEvents.AsNoTracking()
                    .Where(item => item.ServiceDepositId == deposit.Id && item.EventType == "FORFEITED")
                    .SumAsync(item => (decimal?)item.Amount, cancellationToken) ?? 0m;

                deposit.AvailableHeld = held - payment.AmountApplied;
                deposit.Status = DeriveDepositStatus(
                    receipts,
                    deposit.TargetAmount,
                    deposit.AvailableHeld,
                    applications + settledRefunds + payment.AmountApplied + forfeitures);

                db.ServiceDepositEvents.Add(new ServiceDepositEventRecord
                {
                    CompanyId = shopSession.CompanyId,
                    ServiceDepositId = deposit.Id,
                    ServiceOrderId = deposit.ServiceOrderId,
                    ShopId = shopSession.ShopId,
                    EmployeeId = actor.EmployeeId,
                    EventType = "REFUNDED",
                    Amount = payment.AmountApplied,
                    PaymentTransactionId = payment.Id,
                    Reason = payment.Reason,
                    OccurredAt = now
                });
            }

            payment.Status = "SETTLED";
            payment.SettledAt = now;

            await AppendRefundAuditAsync(
                target,
                payment,
                actor,
                targetKind == "SERVICE_DEPOSIT" ? "DEPOSIT_REFUNDED" : "PAYMENT_REFUNDED",
                $"Refund of {payment.AmountApplied.ToString("0.00", CultureInfo.InvariantCulture)} EUR settled. Reason: {payment.Reason}",
                now,
                cancellationToken);

            await db.SaveChangesAsync(cancellationToken);
            var response = await ToDtoAsync(payment, cancellationToken);
            await CompleteIdempotencyAsync(
                SettleOperation, payment.Id, command.IdempotencyKey,
                JsonSerializer.Serialize(response, JsonOptions), now, 200, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }
        catch (PaymentRefundException)
        {
            db.ChangeTracker.Clear();
            throw;
        }
        catch (OverflowException exception)
        {
            db.ChangeTracker.Clear();
            throw new PaymentRefundException("refund_amount_out_of_range", "The refund amount is outside the supported range.", 422, innerException: exception);
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014" or "23505" or "23514")
        {
            db.ChangeTracker.Clear();
            throw new PaymentRefundException(
                "refund_conflict",
                "The refund conflicts with another financial operation or a database integrity rule. Refresh and retry with the same Idempotency-Key.",
                409,
                innerException: exception);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task<PaymentRefundDto> VoidPendingAsync(
        VoidPaymentRefundCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            await SetTransactionTimeoutsAsync(cancellationToken);
            await EnsureActiveShopAsync(cancellationToken);

            var preliminary = await db.PaymentTransactions.AsNoTracking()
                .SingleOrDefaultAsync(item =>
                    item.Id == command.RefundTransactionId &&
                    item.CompanyId == shopSession.CompanyId &&
                    item.ShopId == shopSession.ShopId,
                    cancellationToken);
            if (preliminary is null || preliminary.Kind is not ("REFUND" or "DEPOSIT_REFUND"))
                throw new PaymentRefundException("refund_not_found", "The pending refund was not found in the active Shop.", 404);

            var targetKind = preliminary.Kind == "DEPOSIT_REFUND"
                ? "SERVICE_DEPOSIT"
                : preliminary.SaleId.HasValue ? "SALE" : "SERVICE_ORDER";
            var targetId = preliminary.SaleId ?? preliminary.ServiceOrderId ?? preliminary.ServiceDepositId
                ?? throw new PaymentRefundException("refund_target_invalid", "The refund target is invalid.", 409);
            var target = await LockTargetAsync(targetKind, targetId, cancellationToken);
            var payment = await LockRefundTransactionAsync(command.RefundTransactionId, cancellationToken);
            var reason = command.Reason.Trim();
            var hash = CalculateRequestHash(new { payment.Id, reason });
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var claim = await ClaimIdempotencyAsync(
                "PAYMENT_REFUND_VOID",
                payment.Id,
                command.IdempotencyKey,
                hash,
                now,
                cancellationToken);
            if (claim is IdempotencyReplay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return JsonSerializer.Deserialize<PaymentRefundDto>(replay.ResponseBody, JsonOptions)
                    ?? throw new InvalidOperationException("The stored refund void response is invalid.");
            }

            if (payment.Status != "PENDING")
                throw new PaymentRefundException("refund_not_pending", "Only a PENDING refund can be voided.", 409);

            payment.Status = "VOIDED";
            payment.SettledAt = null;
            await AppendRefundAuditAsync(
                target,
                payment,
                actor,
                targetKind == "SERVICE_DEPOSIT" ? "DEPOSIT_REFUND_VOIDED" : "PAYMENT_REFUND_VOIDED",
                $"Pending refund voided. Reason: {reason}",
                now,
                cancellationToken);

            await db.SaveChangesAsync(cancellationToken);
            var response = await ToDtoAsync(payment, cancellationToken);
            await CompleteIdempotencyAsync(
                "PAYMENT_REFUND_VOID", payment.Id, command.IdempotencyKey,
                JsonSerializer.Serialize(response, JsonOptions), now, 200, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }
        catch (PaymentRefundException)
        {
            db.ChangeTracker.Clear();
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014" or "23505" or "23514")
        {
            db.ChangeTracker.Clear();
            throw new PaymentRefundException(
                "refund_conflict",
                "The refund conflicts with another financial operation or a database integrity rule. Refresh and retry with the same Idempotency-Key.",
                409,
                innerException: exception);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<RefundTargetContext> LockTargetAsync(
        string targetKind,
        long targetId,
        CancellationToken cancellationToken)
    {
        if (targetKind == "SERVICE_ORDER")
        {
            var order = await db.ServiceOrders
                .FromSqlInterpolated($"""
                    SELECT * FROM service_order
                    WHERE id = {targetId} AND company_id = {shopSession.CompanyId}
                    FOR UPDATE
                    """)
                .SingleOrDefaultAsync(cancellationToken);
            if (order is null)
                throw new PaymentRefundException("service_order_not_found", "The ServiceOrder was not found in this Company.", 404);
            return new RefundTargetContext(targetKind, targetId, order.ShopId, order.CompanyId, order, null, null);
        }

        if (targetKind == "SALE")
        {
            var sale = await db.Sales
                .FromSqlInterpolated($"""
                    SELECT * FROM sale
                    WHERE id = {targetId} AND company_id = {shopSession.CompanyId}
                    FOR UPDATE
                    """)
                .SingleOrDefaultAsync(cancellationToken);
            if (sale is null)
                throw new PaymentRefundException("sale_not_found", "The Sale was not found in this Company.", 404);
            return new RefundTargetContext(targetKind, targetId, sale.ShopId, sale.CompanyId, null, sale, null);
        }

        if (targetKind == "SERVICE_DEPOSIT")
        {
            var serviceOrderId = await db.ServiceDeposits.AsNoTracking()
                .Where(item => item.Id == targetId && item.CompanyId == shopSession.CompanyId)
                .Select(item => (long?)item.ServiceOrderId)
                .SingleOrDefaultAsync(cancellationToken);
            if (serviceOrderId is null)
                throw new PaymentRefundException("service_deposit_not_found", "The ServiceDeposit was not found in this Company.", 404);

            var order = await db.ServiceOrders
                .FromSqlInterpolated($"""
                    SELECT * FROM service_order
                    WHERE id = {serviceOrderId.Value} AND company_id = {shopSession.CompanyId}
                    FOR UPDATE
                    """)
                .SingleOrDefaultAsync(cancellationToken);
            var deposit = await db.ServiceDeposits
                .FromSqlInterpolated($"""
                    SELECT * FROM service_deposit
                    WHERE id = {targetId} AND company_id = {shopSession.CompanyId}
                    FOR UPDATE
                    """)
                .SingleOrDefaultAsync(cancellationToken);
            if (order is null || deposit is null)
                throw new PaymentRefundException("service_deposit_not_found", "The ServiceDeposit was not found in this Company.", 404);
            return new RefundTargetContext(targetKind, targetId, deposit.ShopId, deposit.CompanyId, order, null, deposit);
        }

        throw new PaymentRefundException("invalid_target_kind", "The refund target kind is not supported.", 422);
    }

    private void EnsureTargetInActiveShop(RefundTargetContext target)
    {
        if (target.CompanyId != shopSession.CompanyId || target.ShopId != shopSession.ShopId)
            throw new PaymentRefundException("refund_target_not_in_active_shop", "The refund target is not in the active Shop.", 404);
    }

    private static void ValidateTargetEligibility(RefundTargetContext target, string targetKind)
    {
        if (targetKind == "SALE" && target.Sale!.Status == "CANCELLED")
            throw new PaymentRefundException("sale_not_refundable", "A cancelled Sale cannot be refunded.", 409);
        if (targetKind == "SERVICE_ORDER" &&
            (target.ServiceOrder!.Status is not ("NOT_FIXED" or "PICKED") ||
             target.ServiceOrder.TechnicalOutcome != "NOT_FIXED"))
            throw new PaymentRefundException(
                "service_order_not_refundable",
                "A ServiceOrder can be refunded only when its technical outcome is NOT_FIXED and its status is NOT_FIXED or PICKED.",
                409);
        if (targetKind == "SERVICE_DEPOSIT" &&
            (target.Deposit!.Status == "CLOSED" || target.Deposit.AvailableHeld <= 0m))
            throw new PaymentRefundException(
                "deposit_has_no_refundable_held_balance",
                "The ServiceDeposit has no available held balance to refund.",
                409);
    }

    private static void ValidateOriginalTransaction(
        PaymentTransactionRecord original,
        string targetKind,
        long targetId,
        string expectedKind)
    {
        if (original.Kind != expectedKind || original.Status != "SETTLED")
            throw new PaymentRefundException(
                "original_transaction_not_refundable",
                "Refunds must reference a SETTLED original transaction of the matching type.",
                409);

        var originalTargetId = targetKind switch
        {
            "SALE" => original.SaleId,
            "SERVICE_ORDER" => original.ServiceOrderId,
            "SERVICE_DEPOSIT" => original.ServiceDepositId,
            _ => null
        };
        if (originalTargetId != targetId)
            throw new PaymentRefundException(
                "refund_original_target_mismatch",
                "The original payment transaction does not belong to the requested refund target.",
                409);
    }

    private async Task<PaymentTransactionRecord> LockOriginalTransactionAsync(
        long originalTransactionId,
        CancellationToken cancellationToken)
    {
        var original = await db.PaymentTransactions
            .FromSqlInterpolated($"""
                SELECT * FROM payment_transaction
                WHERE id = {originalTransactionId}
                  AND company_id = {shopSession.CompanyId}
                FOR UPDATE
                """)
            .SingleOrDefaultAsync(cancellationToken);
        if (original is null)
            throw new PaymentRefundException("original_transaction_not_found", "The original payment transaction was not found in this Company.", 404);
        return original;
    }

    private async Task<PaymentTransactionRecord> LockRefundTransactionAsync(
        long refundTransactionId,
        CancellationToken cancellationToken)
    {
        var payment = await db.PaymentTransactions
            .FromSqlInterpolated($"""
                SELECT * FROM payment_transaction
                WHERE id = {refundTransactionId}
                  AND company_id = {shopSession.CompanyId}
                  AND shop_id = {shopSession.ShopId}
                FOR UPDATE
                """)
            .SingleOrDefaultAsync(cancellationToken);
        if (payment is null)
            throw new PaymentRefundException("refund_not_found", "The refund transaction was not found in the active Shop.", 404);
        return payment;
    }

    private async Task<List<PaymentAllocationRecord>> LockOriginalAllocationsAsync(
        long originalTransactionId,
        CancellationToken cancellationToken) =>
        await db.PaymentAllocations
            .FromSqlInterpolated($"""
                SELECT * FROM payment_allocation
                WHERE payment_transaction_id = {originalTransactionId}
                ORDER BY id
                FOR UPDATE
                """)
            .ToListAsync(cancellationToken);

    private async Task<decimal> GetReservedRefundAmountAsync(
        long originalAllocationId,
        CancellationToken cancellationToken) =>
        await (
            from allocation in db.PaymentAllocations.AsNoTracking()
            join payment in db.PaymentTransactions.AsNoTracking()
                on allocation.PaymentTransactionId equals payment.Id
            where allocation.OriginalPaymentAllocationId == originalAllocationId &&
                  (payment.Kind == "REFUND" || payment.Kind == "DEPOSIT_REFUND") &&
                  (payment.Status == "PENDING" || payment.Status == "SETTLED" || payment.Status == "REVERSED")
            select (decimal?)allocation.AmountApplied)
            .SumAsync(cancellationToken) ?? 0m;

    private async Task<decimal> GetDepositHeldStateAsync(
        ServiceDepositRecord deposit,
        CancellationToken cancellationToken)
    {
        var receipts = await db.PaymentTransactions.AsNoTracking()
            .Where(item => item.ServiceDepositId == deposit.Id &&
                           item.Kind == "DEPOSIT_RECEIPT" &&
                           item.Status == "SETTLED")
            .SumAsync(item => (decimal?)item.AmountApplied, cancellationToken) ?? 0m;
        var applications = await db.DepositApplications.AsNoTracking()
            .Where(item => item.ServiceDepositId == deposit.Id)
            .SumAsync(item => (decimal?)item.AmountApplied, cancellationToken) ?? 0m;
        var refunds = await db.PaymentTransactions.AsNoTracking()
            .Where(item => item.ServiceDepositId == deposit.Id &&
                           item.Kind == "DEPOSIT_REFUND" &&
                           item.Status == "SETTLED")
            .SumAsync(item => (decimal?)item.AmountApplied, cancellationToken) ?? 0m;
        var forfeitures = await db.ServiceDepositEvents.AsNoTracking()
            .Where(item => item.ServiceDepositId == deposit.Id && item.EventType == "FORFEITED")
            .SumAsync(item => (decimal?)item.Amount, cancellationToken) ?? 0m;
        var held = receipts - applications - refunds - forfeitures;
        var status = DeriveDepositStatus(receipts, deposit.TargetAmount, held, applications + refunds + forfeitures);
        if (held < 0m || status != deposit.Status)
            throw new PaymentRefundException(
                "deposit_projection_mismatch",
                "The ServiceDeposit projection does not match its immutable financial events.",
                409);
        return held;
    }

    private async Task AppendRefundAuditAsync(
        RefundTargetContext target,
        PaymentTransactionRecord payment,
        ValidatedEmployee actor,
        string entryType,
        string description,
        DateTime occurredAt,
        CancellationToken cancellationToken)
    {
        if (target.ServiceOrder is not null)
        {
            ServiceOrderHistorySourceReference source;
            if (entryType.EndsWith("_PENDING", StringComparison.Ordinal))
            {
                var serviceOrderEvent = new ServiceOrderEventRecord
                {
                    CompanyId = shopSession.CompanyId,
                    ServiceOrderId = target.ServiceOrder.Id,
                    ShopId = shopSession.ShopId,
                    EmployeeId = actor.EmployeeId,
                    EventType = entryType,
                    Description = description,
                    PayloadJson = JsonSerializer.Serialize(new
                    {
                        paymentTransactionId = payment.Id,
                        amount = payment.AmountApplied,
                        currencyCode = payment.CurrencyCode,
                        reason = payment.Reason,
                        status = payment.Status
                    }, JsonOptions),
                    OccurredAt = occurredAt
                };
                db.ServiceOrderEvents.Add(serviceOrderEvent);
                await db.SaveChangesAsync(cancellationToken);
                source = new ServiceOrderHistorySourceReference(
                    ServiceOrderHistorySourceType.ServiceOrderEvent,
                    serviceOrderEvent.Id);
            }
            else
            {
                source = new ServiceOrderHistorySourceReference(
                    ServiceOrderHistorySourceType.PaymentTransaction,
                    payment.Id);
            }

            historyRepository.StageAppend(new ServiceOrderHistoryAppendData(
                shopSession.CompanyId,
                target.ServiceOrder.Id,
                shopSession.ShopId,
                actor.EmployeeId,
                actor.EmployeeNameSnapshot,
                entryType,
                description,
                occurredAt,
                source));
            return;
        }

        var payload = JsonSerializer.Serialize(new
        {
            paymentTransactionId = payment.Id,
            originalTransactionId = payment.OriginalTransactionId,
            amount = payment.AmountApplied,
            currency = payment.CurrencyCode,
            reason = payment.Reason,
            description
        }, JsonOptions);
        db.SaleEvents.Add(new SaleEventRecord
        {
            CompanyId = shopSession.CompanyId,
            ShopId = shopSession.ShopId,
            SaleId = target.Sale!.Id,
            EmployeeId = actor.EmployeeId,
            EventType = entryType,
            OccurredAt = occurredAt,
            PayloadJson = payload
        });
    }

    private async Task<PaymentRefundDto> ToDtoAsync(
        PaymentTransactionRecord payment,
        CancellationToken cancellationToken)
    {
        var allocations = await db.PaymentAllocations.AsNoTracking()
            .Where(item => item.PaymentTransactionId == payment.Id)
            .OrderBy(item => item.Id)
            .ToArrayAsync(cancellationToken);
        var methods = await db.PaymentMethods.AsNoTracking()
            .Where(item => allocations.Select(allocation => allocation.PaymentMethodId).Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, item => item.Code, cancellationToken);
        var targetKind = payment.Kind == "DEPOSIT_REFUND"
            ? "SERVICE_DEPOSIT"
            : payment.SaleId.HasValue ? "SALE" : "SERVICE_ORDER";
        var targetId = payment.SaleId ?? payment.ServiceOrderId ?? payment.ServiceDepositId ?? 0;
        return new PaymentRefundDto(
            payment.Id.ToString(CultureInfo.InvariantCulture),
            targetKind,
            targetId.ToString(CultureInfo.InvariantCulture),
            payment.OriginalTransactionId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            payment.Kind,
            payment.Status,
            payment.AmountApplied,
            payment.CurrencyCode,
            payment.Reason ?? string.Empty,
            payment.CreatedAt,
            payment.SettledAt,
            allocations.Select(item => new PaymentRefundAllocationDto(
                item.Id.ToString(CultureInfo.InvariantCulture),
                item.OriginalPaymentAllocationId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                methods[item.PaymentMethodId],
                item.AmountApplied,
                item.CashPaidOut,
                item.CardRefundedAmount,
                item.ProviderReference)).ToArray());
    }

    private async Task EnsureActiveShopAsync(CancellationToken cancellationToken)
    {
        var isActive = await db.Shops.AsNoTracking().AnyAsync(item =>
            item.Id == shopSession.ShopId &&
            item.CompanyId == shopSession.CompanyId &&
            item.IsActive,
            cancellationToken);
        var companyIsActive = await db.Companies.AsNoTracking().AnyAsync(item =>
            item.Id == shopSession.CompanyId && item.IsActive,
            cancellationToken);
        if (!isActive || !companyIsActive)
            throw new PaymentRefundException("shop_session_required", "The active ShopSession is no longer valid.", 401);
    }

    private async Task<IdempotencyClaim> ClaimIdempotencyAsync(
        string operationCode,
        long resourceId,
        Guid key,
        string hash,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
            INSERT INTO idempotency_record
                (shop_id, operation_code, resource_type, resource_id, idempotency_key, request_hash, created_at)
            VALUES
                (@shop_id, @operation_code, @resource_type, @resource_id, @idempotency_key, @request_hash, @created_at)
            ON CONFLICT (shop_id, operation_code, resource_type, resource_id, idempotency_key) DO NOTHING
            RETURNING id
            """;
        AddParameter(command, "shop_id", NpgsqlDbType.Bigint, shopSession.ShopId);
        AddParameter(command, "operation_code", NpgsqlDbType.Varchar, operationCode);
        AddParameter(command, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, resourceId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        AddParameter(command, "request_hash", NpgsqlDbType.Char, hash);
        AddParameter(command, "created_at", NpgsqlDbType.TimestampTz, now);
        if (await command.ExecuteScalarAsync(cancellationToken) is long)
            return new IdempotencyClaimed();

        await using var existing = connection.CreateCommand();
        existing.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        existing.CommandText = """
            SELECT id, request_hash, response_status, response_body::text, expires_at
            FROM idempotency_record
            WHERE shop_id = @shop_id
              AND operation_code = @operation_code
              AND resource_type = @resource_type
              AND resource_id = @resource_id
              AND idempotency_key = @idempotency_key
            FOR UPDATE
            """;
        AddParameter(existing, "shop_id", NpgsqlDbType.Bigint, shopSession.ShopId);
        AddParameter(existing, "operation_code", NpgsqlDbType.Varchar, operationCode);
        AddParameter(existing, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        AddParameter(existing, "resource_id", NpgsqlDbType.Bigint, resourceId);
        AddParameter(existing, "idempotency_key", NpgsqlDbType.Uuid, key);
        await using var reader = await existing.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException("The payment refund idempotency claim could not be acquired or loaded.");
        var id = reader.GetInt64(0);
        var existingHash = reader.GetString(1).Trim();
        var status = reader.IsDBNull(2) ? (int?)null : reader.GetInt32(2);
        var body = reader.IsDBNull(3) ? null : reader.GetString(3);
        var expires = reader.IsDBNull(4) ? (DateTime?)null : DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc);
        await reader.DisposeAsync();

        if (expires is DateTime expiry && expiry <= now)
        {
            await using var delete = connection.CreateCommand();
            delete.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
            delete.CommandText = "DELETE FROM idempotency_record WHERE id = @id";
            AddParameter(delete, "id", NpgsqlDbType.Bigint, id);
            await delete.ExecuteNonQueryAsync(cancellationToken);
            return await ClaimIdempotencyAsync(operationCode, resourceId, key, hash, now, cancellationToken);
        }
        if (!string.Equals(existingHash, hash, StringComparison.Ordinal))
            throw new PaymentRefundException("idempotency_key_reused", "This Idempotency-Key was already used for a different refund request.", 409);
        if (status is null || body is null)
            throw new PaymentRefundException("idempotency_request_in_progress", "The refund request is still being processed. Retry with the same Idempotency-Key.", 409);
        return new IdempotencyReplay(body);
    }

    private async Task CompleteIdempotencyAsync(
        string operationCode,
        long resourceId,
        Guid key,
        string responseBody,
        DateTime completedAt,
        int responseStatus,
        CancellationToken cancellationToken)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
            UPDATE idempotency_record
            SET response_status = @response_status,
                response_body = @response_body,
                completed_at = @completed_at,
                expires_at = @expires_at
            WHERE shop_id = @shop_id
              AND operation_code = @operation_code
              AND resource_type = @resource_type
              AND resource_id = @resource_id
              AND idempotency_key = @idempotency_key
              AND completed_at IS NULL
            """;
        AddParameter(command, "response_status", NpgsqlDbType.Integer, responseStatus);
        AddParameter(command, "response_body", NpgsqlDbType.Jsonb, responseBody);
        AddParameter(command, "completed_at", NpgsqlDbType.TimestampTz, completedAt);
        AddParameter(command, "expires_at", NpgsqlDbType.TimestampTz, completedAt.AddHours(24));
        AddParameter(command, "shop_id", NpgsqlDbType.Bigint, shopSession.ShopId);
        AddParameter(command, "operation_code", NpgsqlDbType.Varchar, operationCode);
        AddParameter(command, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, resourceId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new InvalidOperationException("The payment refund idempotency claim could not be completed.");
    }

    private async Task SetTransactionTimeoutsAsync(CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlRawAsync(
            "SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '15s';",
            cancellationToken);

    private static string DeriveDepositStatus(
        decimal settledReceipts,
        decimal targetAmount,
        decimal availableHeld,
        decimal disposedTotal)
    {
        if (settledReceipts == 0m)
            return "OPEN";
        if (availableHeld == 0m)
            return "CLOSED";
        if (disposedTotal > 0m)
            return "PARTIALLY_DISPOSED";
        return settledReceipts < targetAmount ? "PARTIALLY_FUNDED" : "HELD";
    }

    private static string CalculateRequestHash(object request) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(request, JsonOptions))));

    private static void AddParameter(DbCommand command, string name, NpgsqlDbType type, object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });

    private sealed record RefundTargetContext(
        string Kind,
        long Id,
        long ShopId,
        long CompanyId,
        ServiceOrderRecord? ServiceOrder,
        SaleRecord? Sale,
        ServiceDepositRecord? Deposit);

    private abstract record IdempotencyClaim;
    private sealed record IdempotencyClaimed : IdempotencyClaim;
    private sealed record IdempotencyReplay(string ResponseBody) : IdempotencyClaim;
}
