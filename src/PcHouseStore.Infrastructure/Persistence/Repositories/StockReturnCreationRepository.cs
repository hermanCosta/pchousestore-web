using System.Data;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.History;
using PcHouseStore.Application.Stock.Returns;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class StockReturnCreationRepository(
    PcHouseStoreDbContext db,
    IServiceOrderHistoryRepository historyRepository,
    IShopSessionContext shopSession,
    TimeProvider timeProvider) : IStockReturnCreationRepository
{
    private const string OperationCode = "STOCK_RETURN_CREATE";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<StockReturnCreatedDto> CreateAsync(
        CreateStockReturnCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        var isSale = command.SaleId.HasValue;
        var aggregateId = command.SaleId ?? command.ServiceOrderId!.Value;
        var resourceType = isSale ? "Sale" : "ServiceOrder";

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted, cancellationToken);
            await db.Database.ExecuteSqlRawAsync(
                "SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '15s';", cancellationToken);

            var companyId = shopSession.CompanyId;
            var shopId = shopSession.ShopId;
            var scopeValid =
                await db.Companies.AsNoTracking().AnyAsync(x => x.Id == companyId && x.IsActive, cancellationToken) &&
                await db.Shops.AsNoTracking().AnyAsync(x => x.Id == shopId && x.CompanyId == companyId && x.IsActive,
                    cancellationToken);
            if (!scopeValid)
                throw new StockReturnCreationException("shop_session_required",
                    "The active ShopSession is no longer valid.", 401);

            var selections = command.Lines!;
            var request = new
            {
                command.SaleId,
                command.ServiceOrderId,
                command.RefundPaymentTransactionId,
                Lines = selections.OrderBy(line => line.SourceItemId)
                    .Select(line => new { line.SourceItemId, line.Quantity }).ToArray(),
                Notes = string.IsNullOrWhiteSpace(command.Notes) ? null : command.Notes.Trim()
            };
            var requestHash = Convert.ToHexStringLower(SHA256.HashData(
                Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request, JsonOptions))));
            var claim = await ClaimIdempotencyAsync(shopId, resourceType, aggregateId,
                command.IdempotencyKey, requestHash, cancellationToken);
            if (claim is IdempotencyReplay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return JsonSerializer.Deserialize<StockReturnCreatedDto>(replay.Body, JsonOptions)
                    ?? throw new InvalidOperationException("The stored StockReturn response is invalid.");
            }

            var sourceStatus = isSale
                ? await LockSaleAsync(aggregateId, companyId, shopId, cancellationToken)
                : await LockServiceOrderAsync(aggregateId, companyId, shopId, cancellationToken);
            if (sourceStatus is null)
                throw new StockReturnCreationException(
                    isSale ? "sale_not_found" : "service_order_not_found",
                    "The return source was not found in the active Shop.", 404);

            await ValidateRefundLinkAsync(command, isSale, aggregateId, companyId, cancellationToken,
                sourceStatus);

            var now = timeProvider.GetUtcNow().UtcDateTime;
            var stockReturn = new StockReturnRecord
            {
                CompanyId = companyId,
                ShopId = shopId,
                SaleId = command.SaleId,
                ServiceOrderId = command.ServiceOrderId,
                RefundPaymentTransactionId = command.RefundPaymentTransactionId,
                EmployeeId = actor.EmployeeId,
                Status = "RECEIVED",
                ReturnedAt = now,
                Notes = string.IsNullOrWhiteSpace(command.Notes) ? null : command.Notes.Trim()
            };
            db.StockReturns.Add(stockReturn);
            await db.SaveChangesAsync(cancellationToken);

            var createdLines = new List<StockReturnCreatedLineDto>(selections.Count);
            foreach (var selection in selections)
            {
                var source = isSale
                    ? await ValidateSaleItemAsync(selection.SourceItemId, aggregateId, companyId, shopId,
                        selection.Quantity, cancellationToken)
                    : await ValidateServiceOrderItemAsync(selection.SourceItemId, aggregateId, companyId, shopId,
                        selection.Quantity, cancellationToken);

                var line = new StockReturnLineRecord
                {
                    CompanyId = companyId,
                    ShopId = shopId,
                    StockReturnId = stockReturn.Id,
                    SaleId = command.SaleId,
                    ServiceOrderId = command.ServiceOrderId,
                    SaleItemId = isSale ? selection.SourceItemId : null,
                    ServiceOrderItemId = isSale ? null : selection.SourceItemId,
                    ProductCatalogItemId = source.ProductId,
                    SourceItemType = "PRODUCT",
                    QuantityReceived = selection.Quantity,
                    InspectionStatus = "PENDING_INSPECTION"
                };
                db.StockReturnLines.Add(line);
                await db.SaveChangesAsync(cancellationToken);
                createdLines.Add(new StockReturnCreatedLineDto(
                    line.Id.ToString(), selection.SourceItemId.ToString(), source.ProductId.ToString(),
                    selection.Quantity, line.InspectionStatus));
            }

            if (command.ServiceOrderId is long serviceOrderId)
            {
                var totalQuantity = createdLines.Sum(line => line.QuantityReceived);
                var description =
                    $"Physical return {stockReturn.Id} received for ServiceOrder {serviceOrderId}: {createdLines.Count} line(s), {totalQuantity} unit(s) pending inspection.";
                var orderEvent = new ServiceOrderEventRecord
                {
                    CompanyId = companyId,
                    ServiceOrderId = serviceOrderId,
                    ShopId = shopId,
                    EmployeeId = actor.EmployeeId,
                    EventType = "STOCK_RETURN_RECEIVED",
                    Description = description,
                    PayloadJson = JsonSerializer.Serialize(new
                    {
                        stockReturnId = stockReturn.Id,
                        refundPaymentTransactionId = stockReturn.RefundPaymentTransactionId,
                        returnedAtUtc = now,
                        lines = createdLines.Select(line => new
                        {
                            stockReturnLineId = line.Id,
                            sourceItemId = line.SourceItemId,
                            productCatalogItemId = line.ProductCatalogItemId,
                            quantityReceived = line.QuantityReceived,
                            inspectionStatus = line.InspectionStatus
                        }).ToArray()
                    }, JsonOptions),
                    OccurredAt = now
                };
                db.ServiceOrderEvents.Add(orderEvent);
                await db.SaveChangesAsync(cancellationToken);

                historyRepository.StageAppend(new ServiceOrderHistoryAppendData(
                    companyId, serviceOrderId, shopId, actor.EmployeeId, actor.EmployeeNameSnapshot,
                    "STOCK_RETURN_RECEIVED", description, now,
                    new ServiceOrderHistorySourceReference(
                        ServiceOrderHistorySourceType.ServiceOrderEvent, orderEvent.Id)));
                await db.SaveChangesAsync(cancellationToken);
            }

            var response = new StockReturnCreatedDto(
                stockReturn.Id.ToString(), command.SaleId?.ToString(), command.ServiceOrderId?.ToString(),
                command.RefundPaymentTransactionId?.ToString(), stockReturn.Status, now,
                actor.EmployeeId, actor.EmployeeNameSnapshot, createdLines);
            await CompleteIdempotencyAsync(shopId, resourceType, aggregateId, command.IdempotencyKey,
                JsonSerializer.Serialize(response, JsonOptions), now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }
        catch (StockReturnCreationException)
        {
            db.ChangeTracker.Clear();
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014")
        {
            db.ChangeTracker.Clear();
            throw new StockReturnCreationException("stock_return_conflict",
                "The return source is being changed by another request. Retry with the same Idempotency-Key.",
                409, exception);
        }
        catch (PostgresException exception) when (exception.SqlState is "23503" or "23505" or "23514" or "22003")
        {
            db.ChangeTracker.Clear();
            throw new StockReturnCreationException("stock_return_source_conflict",
                "The selected source item or return quantity is no longer eligible.", 409, exception);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<string?> LockSaleAsync(
        long saleId, long companyId, long shopId, CancellationToken cancellationToken)
    {
        var sale = await db.Sales.FromSqlInterpolated($"""
            SELECT * FROM sale
            WHERE id = {saleId} AND company_id = {companyId} AND shop_id = {shopId}
            FOR UPDATE
            """).SingleOrDefaultAsync(cancellationToken);
        return sale?.Status;
    }

    private async Task<string?> LockServiceOrderAsync(
        long serviceOrderId, long companyId, long shopId, CancellationToken cancellationToken)
    {
        var order = await db.ServiceOrders.FromSqlInterpolated($"""
            SELECT * FROM service_order
            WHERE id = {serviceOrderId} AND company_id = {companyId} AND shop_id = {shopId}
            FOR UPDATE
            """).SingleOrDefaultAsync(cancellationToken);
        return order?.Status;
    }

    private async Task ValidateRefundLinkAsync(
        CreateStockReturnCommand command, bool isSale, long aggregateId, long companyId,
        CancellationToken cancellationToken, string sourceStatus)
    {
        if (sourceStatus == "CANCELLED" && command.RefundPaymentTransactionId is null) return;
        var eligibleSourceStatus = isSale
            ? sourceStatus == "DELIVERED"
            : sourceStatus is "NOT_FIXED" or "PICKED";
        if (!eligibleSourceStatus)
            throw new StockReturnCreationException(
                "stock_return_source_not_eligible",
                "A physical return requires a delivered Sale or a ServiceOrder in NOT_FIXED or PICKED status, unless the source was cancelled.",
                409);
        if (command.RefundPaymentTransactionId is null)
            throw new StockReturnCreationException("stock_return_refund_required",
                "A settled refund linked to this source is required unless the Sale or ServiceOrder is CANCELLED.", 409);

        var refund = await db.PaymentTransactions.AsNoTracking().SingleOrDefaultAsync(payment =>
            payment.Id == command.RefundPaymentTransactionId.Value &&
            payment.CompanyId == companyId &&
            payment.Kind == "REFUND" &&
            payment.Status == "SETTLED" &&
            (isSale
                ? payment.SaleId == aggregateId && payment.ServiceOrderId == null
                : payment.ServiceOrderId == aggregateId && payment.SaleId == null),
            cancellationToken);
        if (refund is null)
            throw new StockReturnCreationException("stock_return_refund_target_mismatch",
                "The linked refund must be SETTLED and belong to the same Sale or ServiceOrder.", 409);
    }

    private async Task<SourceItem> ValidateSaleItemAsync(
        long itemId, long saleId, long companyId, long shopId, int quantity,
        CancellationToken cancellationToken)
    {
        var item = await db.SaleItems.FromSqlInterpolated($"""
            SELECT * FROM sale_item
            WHERE id = {itemId} AND sale_id = {saleId} AND company_id = {companyId}
            FOR UPDATE
            """).SingleOrDefaultAsync(cancellationToken);
        if (item is null)
            throw new StockReturnCreationException("sale_item_not_found",
                "A selected SaleItem does not belong to this Sale.", 404);
        if (item.ItemKindSnapshot != "PRODUCT")
            throw new StockReturnCreationException("stock_return_product_only",
                "Only Product SaleItems can be physically returned to inventory.", 409);

        var trackingMode = await db.CatalogItems.AsNoTracking()
            .Where(product => product.Id == item.CatalogItemId && product.CompanyId == companyId)
            .Select(product => product.InventoryTrackingMode)
            .SingleOrDefaultAsync(cancellationToken);
        if (trackingMode != "QUANTITY")
            throw new StockReturnCreationException("stock_return_serialized_unit_unsupported",
                "This return workflow supports quantity-tracked Products only.", 409);

        var consumed = await ScalarLongAsync("""
            SELECT COALESCE(SUM(-quantity_delta), 0)
            FROM inventory_movement
            WHERE movement_kind = 'SALE_CONSUMPTION'
              AND sale_item_id = @item_id AND sale_id = @sale_id AND company_id = @company_id
            """, cancellationToken, ("item_id", itemId), ("sale_id", saleId), ("company_id", companyId));
        var alreadyReturned = await ScalarLongAsync("""
            SELECT COALESCE(SUM(quantity_received), 0)
            FROM stock_return_line
            WHERE sale_item_id = @item_id AND sale_id = @sale_id AND company_id = @company_id
            """, cancellationToken, ("item_id", itemId), ("sale_id", saleId), ("company_id", companyId));
        EnsureReturnQuantity(quantity, consumed, alreadyReturned);
        return new SourceItem(item.CatalogItemId);
    }

    private async Task<SourceItem> ValidateServiceOrderItemAsync(
        long itemId, long serviceOrderId, long companyId, long shopId, int quantity,
        CancellationToken cancellationToken)
    {
        var item = await db.ServiceOrderItems.FromSqlInterpolated($"""
            SELECT * FROM service_order_item
            WHERE id = {itemId} AND service_order_id = {serviceOrderId} AND company_id = {companyId}
            FOR UPDATE
            """).SingleOrDefaultAsync(cancellationToken);
        if (item is null)
            throw new StockReturnCreationException("service_order_item_not_found",
                "A selected ServiceOrderItem does not belong to this ServiceOrder.", 404);
        if (item.ItemType != "PRODUCT")
            throw new StockReturnCreationException("stock_return_product_only",
                "Only Product ServiceOrderItems can be physically returned to inventory.", 409);

        var trackingMode = await db.CatalogItems.AsNoTracking()
            .Where(product => product.Id == item.CatalogItemId && product.CompanyId == companyId)
            .Select(product => product.InventoryTrackingMode)
            .SingleOrDefaultAsync(cancellationToken);
        if (trackingMode != "QUANTITY")
            throw new StockReturnCreationException("stock_return_serialized_unit_unsupported",
                "This return workflow supports quantity-tracked Products only.", 409);

        var consumed = await ScalarLongAsync("""
            SELECT COALESCE(SUM(-movement.quantity_delta), 0)
            FROM inventory_movement movement
            JOIN inventory_reservation_line reservation_line
              ON reservation_line.id = movement.inventory_reservation_line_id
            WHERE movement.movement_kind IN ('SERVICE_CONSUMPTION', 'SERVICE_CONSUMPTION_REVERSAL')
              AND reservation_line.service_order_item_id = @item_id
              AND reservation_line.service_order_id = @order_id
              AND reservation_line.company_id = @company_id
            """, cancellationToken, ("item_id", itemId), ("order_id", serviceOrderId),
            ("company_id", companyId));
        var alreadyReturned = await ScalarLongAsync("""
            SELECT COALESCE(SUM(quantity_received), 0)
            FROM stock_return_line
            WHERE service_order_item_id = @item_id
              AND service_order_id = @order_id AND company_id = @company_id
            """, cancellationToken, ("item_id", itemId), ("order_id", serviceOrderId),
            ("company_id", companyId));
        EnsureReturnQuantity(quantity, consumed, alreadyReturned);
        return new SourceItem(item.CatalogItemId);
    }

    private static void EnsureReturnQuantity(int requested, long consumed, long alreadyReturned)
    {
        if (consumed - alreadyReturned < requested)
            throw new StockReturnCreationException("stock_return_exceeds_net_consumed_quantity",
                "Return quantity cannot exceed the source item's net consumed quantity less all previously received returns.",
                409);
    }

    private async Task<long> ScalarLongAsync(
        string sql, CancellationToken cancellationToken, params (string Name, long Value)[] parameters)
    {
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = sql;
        foreach (var parameter in parameters)
            Add(command, parameter.Name, NpgsqlDbType.Bigint, parameter.Value);
        var value = await command.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt64(value);
    }

    private async Task<IdempotencyClaim> ClaimIdempotencyAsync(
        long shopId, string resourceType, long resourceId, Guid key, string hash,
        CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        await using var insert = connection.CreateCommand();
        insert.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        insert.CommandText = """
            INSERT INTO idempotency_record
                (shop_id, operation_code, resource_type, resource_id, idempotency_key, request_hash, created_at)
            VALUES (@shop_id, @operation_code, @resource_type, @resource_id, @idempotency_key, @request_hash, @created_at)
            ON CONFLICT (shop_id, operation_code, resource_type, resource_id, idempotency_key) DO NOTHING
            RETURNING id
            """;
        Add(insert, "shop_id", NpgsqlDbType.Bigint, shopId);
        Add(insert, "operation_code", NpgsqlDbType.Varchar, OperationCode);
        Add(insert, "resource_type", NpgsqlDbType.Varchar, resourceType);
        Add(insert, "resource_id", NpgsqlDbType.Bigint, resourceId);
        Add(insert, "idempotency_key", NpgsqlDbType.Uuid, key);
        Add(insert, "request_hash", NpgsqlDbType.Char, hash);
        Add(insert, "created_at", NpgsqlDbType.TimestampTz, timeProvider.GetUtcNow().UtcDateTime);
        if (await insert.ExecuteScalarAsync(cancellationToken) is long) return new IdempotencyClaimed();

        await using var query = connection.CreateCommand();
        query.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        query.CommandText = """
            SELECT id, request_hash, response_status, response_body::text, expires_at
            FROM idempotency_record
            WHERE shop_id = @shop_id AND operation_code = @operation_code
              AND resource_type = @resource_type AND resource_id = @resource_id
              AND idempotency_key = @idempotency_key
            FOR UPDATE
            """;
        Add(query, "shop_id", NpgsqlDbType.Bigint, shopId);
        Add(query, "operation_code", NpgsqlDbType.Varchar, OperationCode);
        Add(query, "resource_type", NpgsqlDbType.Varchar, resourceType);
        Add(query, "resource_id", NpgsqlDbType.Bigint, resourceId);
        Add(query, "idempotency_key", NpgsqlDbType.Uuid, key);
        await using var reader = await query.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException("The StockReturn idempotency record could not be loaded.");
        var existingId = reader.GetInt64(0);
        var existingHash = reader.GetString(1).Trim();
        var responseStatus = reader.IsDBNull(2) ? (int?)null : reader.GetInt32(2);
        var responseBody = reader.IsDBNull(3) ? null : reader.GetString(3);
        var expiresAt = reader.IsDBNull(4)
            ? (DateTime?)null
            : DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc);
        await reader.DisposeAsync();

        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (expiresAt is DateTime expiry && expiry <= now)
        {
            await using var delete = connection.CreateCommand();
            delete.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
            delete.CommandText = "DELETE FROM idempotency_record WHERE id = @id AND expires_at <= @now";
            Add(delete, "id", NpgsqlDbType.Bigint, existingId);
            Add(delete, "now", NpgsqlDbType.TimestampTz, now);
            await delete.ExecuteNonQueryAsync(cancellationToken);
            return await ClaimIdempotencyAsync(shopId, resourceType, resourceId, key, hash, cancellationToken);
        }

        if (!string.Equals(existingHash, hash, StringComparison.Ordinal))
            throw new StockReturnCreationException("idempotency_key_reused",
                "This Idempotency-Key was already used for a different StockReturn request.", 409);
        if (responseStatus is null || responseBody is null)
            throw new StockReturnCreationException("idempotency_request_in_progress",
                "The StockReturn request is still being processed. Retry with the same Idempotency-Key.", 409);
        return new IdempotencyReplay(responseBody);
    }

    private async Task CompleteIdempotencyAsync(
        long shopId, string resourceType, long resourceId, Guid key, string body, DateTime completedAt,
        CancellationToken cancellationToken)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
            UPDATE idempotency_record
            SET response_status = 201, response_body = @body,
                completed_at = @completed_at, expires_at = @expires_at
            WHERE shop_id = @shop_id AND operation_code = @operation_code
              AND resource_type = @resource_type AND resource_id = @resource_id
              AND idempotency_key = @key AND completed_at IS NULL
            """;
        Add(command, "body", NpgsqlDbType.Jsonb, body);
        Add(command, "completed_at", NpgsqlDbType.TimestampTz, completedAt);
        Add(command, "expires_at", NpgsqlDbType.TimestampTz, completedAt.AddHours(24));
        Add(command, "shop_id", NpgsqlDbType.Bigint, shopId);
        Add(command, "operation_code", NpgsqlDbType.Varchar, OperationCode);
        Add(command, "resource_type", NpgsqlDbType.Varchar, resourceType);
        Add(command, "resource_id", NpgsqlDbType.Bigint, resourceId);
        Add(command, "key", NpgsqlDbType.Uuid, key);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new InvalidOperationException("The StockReturn idempotency record could not be completed.");
    }

    private static void Add(DbCommand command, string name, NpgsqlDbType type, object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });

    private sealed record SourceItem(long ProductId);
    private abstract record IdempotencyClaim;
    private sealed record IdempotencyClaimed : IdempotencyClaim;
    private sealed record IdempotencyReplay(string Body) : IdempotencyClaim;
}
