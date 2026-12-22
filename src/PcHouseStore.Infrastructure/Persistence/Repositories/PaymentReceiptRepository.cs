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
using PcHouseStore.Application.Finance.PaymentReceipts;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.History;
using PcHouseStore.Application.Stock.Settlement;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class PaymentReceiptRepository(
    PcHouseStoreDbContext db,
    IShopSessionContext shopSession,
    IServiceOrderHistoryRepository historyRepository,
    IServiceOrderSettlementStockConsumer stockConsumer,
    ISaleSettlementStockConsumer saleStockConsumer,
    TimeProvider timeProvider) : IPaymentReceiptRepository
{
    private const string OperationCode = "SERVICE_ORDER_PAYMENT_RECEIPT";
    private const string ResourceType = "ServiceOrder";
    private const string SaleOperationCode = "SALE_PAYMENT_RECEIPT";
    private const string SaleResourceType = "Sale";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<PaymentReceiptDto> RecordServiceOrderPaymentAsync(
        RecordServiceOrderPaymentCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '15s';", cancellationToken);

            var companyId = shopSession.CompanyId;
            var shopId = shopSession.ShopId;
            if (!await db.Companies.AsNoTracking().AnyAsync(x => x.Id == companyId && x.IsActive, cancellationToken) ||
                !await db.Shops.AsNoTracking().AnyAsync(x => x.Id == shopId && x.CompanyId == companyId && x.IsActive, cancellationToken))
                throw new PaymentReceiptException("shop_session_required", "The active ShopSession is no longer valid.", 401);

            var allocations = command.Allocations!.Select(x => x with
            {
                PaymentMethodCode = x.PaymentMethodCode.Trim().ToUpperInvariant(),
                ProviderReference = string.IsNullOrWhiteSpace(x.ProviderReference) ? null : x.ProviderReference.Trim()
            }).ToArray();
            var requestHash = CalculateRequestHash(new
            {
                command.ServiceOrderId,
                allocations = allocations.Select(x => new
                {
                    paymentMethodCode = x.PaymentMethodCode,
                    amountApplied = x.AmountApplied,
                    amountTendered = x.AmountTendered,
                    changeAmount = x.ChangeAmount,
                    providerReference = x.ProviderReference
                }).ToArray()
            });
            var order = await db.ServiceOrders
                .FromSqlInterpolated($"""
                    SELECT * FROM service_order
                    WHERE id = {command.ServiceOrderId}
                      AND company_id = {companyId}
                      AND shop_id = {shopId}
                    FOR UPDATE
                    """)
                .SingleOrDefaultAsync(cancellationToken);
            if (order is null)
                throw new PaymentReceiptException("service_order_not_found", "The ServiceOrder was not found in the active Shop.", 404);
            if (order.CurrencyCode != "EUR")
                throw new PaymentReceiptException("unsupported_currency", "Payment receipts are currently restricted to EUR.", 422);

            // Claim/replay before mutable payable-state checks: a retry after full settlement
            // must return the canonical response instead of failing because the balance is zero.
            // The ServiceOrder row is always the first lock for financial mutations.
            var claim = await ClaimIdempotencyAsync(shopId, command.ServiceOrderId, command.IdempotencyKey, requestHash, OperationCode, ResourceType, cancellationToken);
            if (claim is IdempotencyReplay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return JsonSerializer.Deserialize<PaymentReceiptDto>(replay.ResponseBody, JsonOptions)
                    ?? throw new InvalidOperationException("The stored payment receipt response is invalid.");
            }

            if (order.Status is "CANCELLED" or "PICKED" || order.BalanceDue <= 0m)
                throw new PaymentReceiptException("service_order_not_payable", "The ServiceOrder has no outstanding payable balance.", 409);

            var settledTotal = await db.PaymentTransactions.AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.ServiceOrderId == order.Id &&
                            x.Kind == "PAYMENT" && x.Status == "SETTLED")
                .SumAsync(x => (decimal?)x.AmountApplied, cancellationToken) ?? 0m;
            var appliedDeposits = await db.DepositApplications.AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.ServiceOrderId == order.Id)
                .SumAsync(x => (decimal?)x.AmountApplied, cancellationToken) ?? 0m;
            var computedBalance = order.Total - settledTotal - appliedDeposits;
            if (computedBalance != order.BalanceDue)
                throw new PaymentReceiptException("balance_projection_mismatch",
                    "The stored ServiceOrder balance does not match the settled payment ledger. Reconciliation is required before receiving another payment.", 409);

            var amount = allocations.Sum(x => x.AmountApplied);
            if (amount > computedBalance)
                throw new PaymentReceiptException("payment_exceeds_balance",
                    "The payment amount cannot exceed the outstanding ServiceOrder balance.", 422,
                    [new("allocations", "overpayment_not_allowed", $"Outstanding balance is {computedBalance.ToString("0.00", CultureInfo.InvariantCulture)} EUR.")]);

            var methods = await (from method in db.PaymentMethods.AsNoTracking()
                                 join shopMethod in db.ShopPaymentMethods.AsNoTracking()
                                     on method.Id equals shopMethod.PaymentMethodId
                                 where method.IsActive && shopMethod.Enabled && shopMethod.ShopId == shopId
                                 select new { method.Id, method.Code }).ToListAsync(cancellationToken);
            var methodByCode = methods.ToDictionary(x => x.Code, x => x.Id, StringComparer.Ordinal);
            if (allocations.Any(x => !methodByCode.ContainsKey(x.PaymentMethodCode)))
                throw new PaymentReceiptException("payment_method_not_enabled",
                    "One or more payment methods are not enabled for the active Shop.", 422);

            var now = timeProvider.GetUtcNow().UtcDateTime;
            var payment = new PaymentTransactionRecord
            {
                CompanyId = companyId,
                ShopId = shopId,
                EmployeeId = actor.EmployeeId,
                ServiceOrderId = order.Id,
                Kind = "PAYMENT",
                AmountApplied = amount,
                CurrencyCode = order.CurrencyCode,
                CashRoundingAdjustment = 0m,
                Status = "PENDING",
                CreatedAt = now
            };
            db.PaymentTransactions.Add(payment);
            await db.SaveChangesAsync(cancellationToken);

            foreach (var allocation in allocations)
                db.PaymentAllocations.Add(new PaymentAllocationRecord
                {
                    PaymentTransactionId = payment.Id,
                    PaymentMethodId = methodByCode[allocation.PaymentMethodCode],
                    AmountApplied = allocation.AmountApplied,
                    AmountTendered = allocation.AmountTendered,
                    ChangeAmount = allocation.ChangeAmount,
                    ProviderReference = allocation.ProviderReference,
                    MetadataJson = "{}"
                });
            await db.SaveChangesAsync(cancellationToken);

            // CARD is recorded only after the external terminal has approved the payment.
            payment.Status = "SETTLED";
            payment.SettledAt = now;
            order.BalanceDue = computedBalance - amount;

            await db.SaveChangesAsync(cancellationToken);

            if (order.BalanceDue == 0m && order.Status == "FIXED")
                try
                {
                    var stockConsumption = await stockConsumer.ConsumeFixedServiceOrderReservationsAsync(
                        order.Id,
                        companyId,
                        shopId,
                        actor.EmployeeId,
                        order.DisplayNumber,
                        now,
                        cancellationToken);
                    if (stockConsumption.Lines.Count > 0)
                    {
                        var stockDescription = $"Consumed {stockConsumption.TotalQuantity} reserved Product unit(s) for ServiceOrder {order.DisplayNumber} after full financial settlement.";
                        var stockEvent = new ServiceOrderEventRecord
                        {
                            CompanyId = companyId,
                            ServiceOrderId = order.Id,
                            ShopId = shopId,
                            EmployeeId = actor.EmployeeId,
                            EventType = "SERVICE_ORDER_PARTS_CONSUMED_ON_SETTLEMENT",
                            Description = stockDescription,
                            PayloadJson = JsonSerializer.Serialize(new
                            {
                                serviceOrderId = order.Id,
                                displayNumber = order.DisplayNumber,
                                totalQuantity = stockConsumption.TotalQuantity,
                                lines = stockConsumption.Lines
                            }, JsonOptions),
                            OccurredAt = now
                        };
                        db.ServiceOrderEvents.Add(stockEvent);
                        await db.SaveChangesAsync(cancellationToken);
                        historyRepository.StageAppend(new ServiceOrderHistoryAppendData(
                            companyId, order.Id, shopId, actor.EmployeeId, actor.EmployeeNameSnapshot,
                            "STOCK_CONSUMPTION", stockDescription, now,
                            new ServiceOrderHistorySourceReference(
                                ServiceOrderHistorySourceType.ServiceOrderEvent, stockEvent.Id)));
                    }
                }
                catch (StockSettlementException exception)
                {
                    throw new PaymentReceiptException(exception.Code, exception.Message, exception.StatusCode, innerException: exception);
                }

            historyRepository.StageAppend(new ServiceOrderHistoryAppendData(
                companyId, order.Id, shopId, actor.EmployeeId, actor.EmployeeNameSnapshot,
                "PAYMENT_RECEIVED",
                $"Payment of {amount.ToString("0.00", CultureInfo.InvariantCulture)} EUR received. Remaining balance: {order.BalanceDue.ToString("0.00", CultureInfo.InvariantCulture)} EUR.",
                now,
                new ServiceOrderHistorySourceReference(ServiceOrderHistorySourceType.PaymentTransaction, payment.Id)));

            await db.SaveChangesAsync(cancellationToken);
            var response = new PaymentReceiptDto(
                payment.Id.ToString(CultureInfo.InvariantCulture),
                "SERVICE_ORDER",
                order.Id.ToString(CultureInfo.InvariantCulture),
                payment.Kind,
                payment.Status,
                payment.AmountApplied,
                payment.CurrencyCode,
                payment.CreatedAt,
                payment.SettledAt!.Value,
                order.BalanceDue,
                allocations.Select(x => new PaymentReceiptAllocationDto(
                    x.PaymentMethodCode, x.AmountApplied, x.AmountTendered, x.ChangeAmount, x.ProviderReference)).ToArray());
            await CompleteIdempotencyAsync(shopId, order.Id, command.IdempotencyKey,
                JsonSerializer.Serialize(response, JsonOptions), now, OperationCode, ResourceType, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }
        catch (PaymentReceiptException)
        {
            db.ChangeTracker.Clear();
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014")
        {
            db.ChangeTracker.Clear();
            throw new PaymentReceiptException("payment_receipt_conflict",
                "The ServiceOrder or its inventory is being changed by another request. Refresh and retry with a new Idempotency-Key.", 409, innerException: exception);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task<PaymentReceiptDto> RecordSalePaymentAsync(
        RecordSalePaymentCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '15s';", cancellationToken);

            var companyId = shopSession.CompanyId;
            var shopId = shopSession.ShopId;
            if (!await db.Companies.AsNoTracking().AnyAsync(x => x.Id == companyId && x.IsActive, cancellationToken) ||
                !await db.Shops.AsNoTracking().AnyAsync(x => x.Id == shopId && x.CompanyId == companyId && x.IsActive, cancellationToken))
                throw new PaymentReceiptException("shop_session_required", "The active ShopSession is no longer valid.", 401);

            var allocations = command.Allocations!.Select(x => x with
            {
                PaymentMethodCode = x.PaymentMethodCode.Trim().ToUpperInvariant(),
                ProviderReference = string.IsNullOrWhiteSpace(x.ProviderReference) ? null : x.ProviderReference.Trim()
            }).ToArray();
            var requestHash = CalculateRequestHash(new
            {
                command.SaleId,
                allocations = allocations.Select(x => new
                {
                    paymentMethodCode = x.PaymentMethodCode,
                    amountApplied = x.AmountApplied,
                    amountTendered = x.AmountTendered,
                    changeAmount = x.ChangeAmount,
                    providerReference = x.ProviderReference
                }).ToArray()
            });

            var sale = await db.Sales
                .FromSqlInterpolated($"""
                    SELECT * FROM sale
                    WHERE id = {command.SaleId}
                      AND company_id = {companyId}
                      AND shop_id = {shopId}
                    FOR UPDATE
                    """)
                .SingleOrDefaultAsync(cancellationToken);
            if (sale is null)
                throw new PaymentReceiptException("sale_not_found", "The Sale was not found in the active Shop.", 404);
            if (sale.CurrencyCode != "EUR")
                throw new PaymentReceiptException("unsupported_currency", "Payment receipts are currently restricted to EUR.", 422);

            // Replay is checked under the Sale aggregate lock before mutable settlement-state checks.
            var claim = await ClaimIdempotencyAsync(shopId, sale.Id, command.IdempotencyKey,
                requestHash, SaleOperationCode, SaleResourceType, cancellationToken);
            if (claim is IdempotencyReplay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return JsonSerializer.Deserialize<PaymentReceiptDto>(replay.ResponseBody, JsonOptions)
                    ?? throw new InvalidOperationException("The stored Sale payment receipt response is invalid.");
            }

            if (sale.Status != "OPEN")
                throw new PaymentReceiptException("sale_not_payable", "Only an OPEN Sale can receive payment.", 409);

            var settledTotal = await db.PaymentTransactions.AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.SaleId == sale.Id &&
                            x.Kind == "PAYMENT" && x.Status == "SETTLED")
                .SumAsync(x => (decimal?)x.AmountApplied, cancellationToken) ?? 0m;
            var computedBalance = sale.Total - settledTotal;
            if (computedBalance <= 0m)
                throw new PaymentReceiptException("sale_not_payable", "The Sale has no outstanding payable balance.", 409);

            var amount = allocations.Sum(x => x.AmountApplied);
            if (amount > computedBalance)
                throw new PaymentReceiptException("payment_exceeds_balance",
                    "The payment amount cannot exceed the outstanding Sale balance.", 422,
                    [new("allocations", "overpayment_not_allowed",
                        $"Outstanding balance is {computedBalance.ToString("0.00", CultureInfo.InvariantCulture)} EUR.")]);

            var methods = await (from method in db.PaymentMethods.AsNoTracking()
                                 join shopMethod in db.ShopPaymentMethods.AsNoTracking()
                                     on method.Id equals shopMethod.PaymentMethodId
                                 where method.IsActive && shopMethod.Enabled && shopMethod.ShopId == shopId
                                 select new { method.Id, method.Code }).ToListAsync(cancellationToken);
            var methodByCode = methods.ToDictionary(x => x.Code, x => x.Id, StringComparer.Ordinal);
            if (allocations.Any(x => !methodByCode.ContainsKey(x.PaymentMethodCode)))
                throw new PaymentReceiptException("payment_method_not_enabled",
                    "One or more payment methods are not enabled for the active Shop.", 422);

            var now = timeProvider.GetUtcNow().UtcDateTime;
            var payment = new PaymentTransactionRecord
            {
                CompanyId = companyId,
                ShopId = shopId,
                EmployeeId = actor.EmployeeId,
                SaleId = sale.Id,
                Kind = "PAYMENT",
                AmountApplied = amount,
                CurrencyCode = sale.CurrencyCode,
                CashRoundingAdjustment = 0m,
                Status = "PENDING",
                CreatedAt = now
            };
            db.PaymentTransactions.Add(payment);
            await db.SaveChangesAsync(cancellationToken);

            foreach (var allocation in allocations)
                db.PaymentAllocations.Add(new PaymentAllocationRecord
                {
                    PaymentTransactionId = payment.Id,
                    PaymentMethodId = methodByCode[allocation.PaymentMethodCode],
                    AmountApplied = allocation.AmountApplied,
                    AmountTendered = allocation.AmountTendered,
                    ChangeAmount = allocation.ChangeAmount,
                    ProviderReference = allocation.ProviderReference,
                    MetadataJson = "{}"
                });
            await db.SaveChangesAsync(cancellationToken);

            // CARD is recorded as SETTLED only after the external terminal has approved it.
            payment.Status = "SETTLED";
            payment.SettledAt = now;
            var remainingBalance = computedBalance - amount;
            await db.SaveChangesAsync(cancellationToken);

            if (remainingBalance == 0m)
            {
                try
                {
                    await saleStockConsumer.ConsumeSaleProductsAsync(
                        sale.Id, companyId, shopId, actor.EmployeeId, now, cancellationToken);
                }
                catch (StockSettlementException exception)
                {
                    throw new PaymentReceiptException(exception.Code, exception.Message,
                        exception.StatusCode, innerException: exception);
                }
            }

            db.SaleEvents.Add(new SaleEventRecord
            {
                CompanyId = companyId,
                ShopId = shopId,
                SaleId = sale.Id,
                EmployeeId = actor.EmployeeId,
                EventType = "SALE_PAYMENT_RECEIVED",
                OccurredAt = now,
                PayloadJson = JsonSerializer.Serialize(new
                {
                    paymentTransactionId = payment.Id,
                    amountApplied = amount,
                    currencyCode = sale.CurrencyCode,
                    remainingBalance,
                    stockConsumed = remainingBalance == 0m
                }, JsonOptions)
            });
            await db.SaveChangesAsync(cancellationToken);

            var response = new PaymentReceiptDto(
                payment.Id.ToString(CultureInfo.InvariantCulture),
                "SALE",
                sale.Id.ToString(CultureInfo.InvariantCulture),
                payment.Kind,
                payment.Status,
                payment.AmountApplied,
                payment.CurrencyCode,
                payment.CreatedAt,
                payment.SettledAt!.Value,
                remainingBalance,
                allocations.Select(x => new PaymentReceiptAllocationDto(
                    x.PaymentMethodCode, x.AmountApplied, x.AmountTendered, x.ChangeAmount, x.ProviderReference)).ToArray());
            await CompleteIdempotencyAsync(shopId, sale.Id, command.IdempotencyKey,
                JsonSerializer.Serialize(response, JsonOptions), now, SaleOperationCode, SaleResourceType, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }
        catch (PaymentReceiptException)
        {
            db.ChangeTracker.Clear();
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014")
        {
            db.ChangeTracker.Clear();
            throw new PaymentReceiptException("payment_receipt_conflict",
                "The Sale or its inventory is being changed by another request. Refresh and retry with a new Idempotency-Key.",
                409, innerException: exception);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<IdempotencyClaim> ClaimIdempotencyAsync(
        long shopId, long orderId, Guid key, string hash, string operationCode, string resourceType, CancellationToken cancellationToken)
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
        AddParameter(command, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(command, "operation_code", NpgsqlDbType.Varchar, operationCode);
        AddParameter(command, "resource_type", NpgsqlDbType.Varchar, resourceType);
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, orderId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        AddParameter(command, "request_hash", NpgsqlDbType.Char, hash);
        AddParameter(command, "created_at", NpgsqlDbType.TimestampTz, timeProvider.GetUtcNow().UtcDateTime);
        if (await command.ExecuteScalarAsync(cancellationToken) is long) return new IdempotencyClaimed();

        await using var existing = connection.CreateCommand();
        existing.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        existing.CommandText = """
            SELECT id, request_hash, response_status, response_body::text, expires_at
            FROM idempotency_record
            WHERE shop_id = @shop_id AND operation_code = @operation_code
              AND resource_type = @resource_type AND resource_id = @resource_id
              AND idempotency_key = @idempotency_key
            FOR UPDATE
            """;
        AddParameter(existing, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(existing, "operation_code", NpgsqlDbType.Varchar, operationCode);
        AddParameter(existing, "resource_type", NpgsqlDbType.Varchar, resourceType);
        AddParameter(existing, "resource_id", NpgsqlDbType.Bigint, orderId);
        AddParameter(existing, "idempotency_key", NpgsqlDbType.Uuid, key);
        await using var reader = await existing.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException("The payment receipt idempotency claim could not be acquired or loaded.");
        var id = reader.GetInt64(0);
        var existingHash = reader.GetString(1).Trim();
        var status = reader.IsDBNull(2) ? (int?)null : reader.GetInt32(2);
        var body = reader.IsDBNull(3) ? null : reader.GetString(3);
        var expires = reader.IsDBNull(4) ? (DateTime?)null : DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc);
        await reader.DisposeAsync();
        if (expires is DateTime expiry && expiry <= timeProvider.GetUtcNow().UtcDateTime)
        {
            await using var delete = connection.CreateCommand();
            delete.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
            delete.CommandText = "DELETE FROM idempotency_record WHERE id = @id";
            AddParameter(delete, "id", NpgsqlDbType.Bigint, id);
            await delete.ExecuteNonQueryAsync(cancellationToken);
            return await ClaimIdempotencyAsync(shopId, orderId, key, hash, operationCode, resourceType, cancellationToken);
        }
        if (!string.Equals(existingHash, hash, StringComparison.Ordinal))
            throw new PaymentReceiptException("idempotency_key_reused", "This Idempotency-Key was already used for a different payment receipt request.", 409);
        if (status is null || body is null)
            throw new PaymentReceiptException("idempotency_request_in_progress", "The payment receipt request is still being processed. Retry with the same Idempotency-Key.", 409);
        return new IdempotencyReplay(body);
    }

    private async Task CompleteIdempotencyAsync(
        long shopId, long orderId, Guid key, string responseBody, DateTime completedAt,
        string operationCode, string resourceType, CancellationToken cancellationToken)
    {
        var command = db.Database.GetDbConnection().CreateCommand();
        await using (command)
        {
            command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
            command.CommandText = """
                UPDATE idempotency_record
                SET response_status = 200, response_body = @response_body,
                    completed_at = @completed_at, expires_at = @expires_at
                WHERE shop_id = @shop_id AND operation_code = @operation_code
                  AND resource_type = @resource_type AND resource_id = @resource_id
                  AND idempotency_key = @idempotency_key AND completed_at IS NULL
                """;
            AddParameter(command, "response_body", NpgsqlDbType.Jsonb, responseBody);
            AddParameter(command, "completed_at", NpgsqlDbType.TimestampTz, completedAt);
            AddParameter(command, "expires_at", NpgsqlDbType.TimestampTz, completedAt.AddHours(24));
            AddParameter(command, "shop_id", NpgsqlDbType.Bigint, shopId);
            AddParameter(command, "operation_code", NpgsqlDbType.Varchar, operationCode);
            AddParameter(command, "resource_type", NpgsqlDbType.Varchar, resourceType);
            AddParameter(command, "resource_id", NpgsqlDbType.Bigint, orderId);
            AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
            if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
                throw new InvalidOperationException("The payment receipt idempotency claim could not be completed.");
        }
    }

    private static string CalculateRequestHash(object request) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request, JsonOptions))));

    private static void AddParameter(DbCommand command, string name, NpgsqlDbType type, object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });

    private abstract record IdempotencyClaim;
    private sealed record IdempotencyClaimed : IdempotencyClaim;
    private sealed record IdempotencyReplay(string ResponseBody) : IdempotencyClaim;
}
