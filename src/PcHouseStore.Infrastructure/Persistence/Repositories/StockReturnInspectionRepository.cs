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
using PcHouseStore.Infrastructure.Persistence.Entities;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class StockReturnInspectionRepository(
    PcHouseStoreDbContext db,
    IServiceOrderHistoryRepository historyRepository,
    IShopSessionContext shopSession,
    TimeProvider timeProvider)
    : IStockReturnInspectionRepository
{
    private const string OperationCode = "STOCK_RETURN_INSPECTION";
    private const string ResourceType = "StockReturnLine";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<StockReturnLineInspectionDto> InspectAsync(
        InspectStockReturnLineCommand command, ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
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
                throw new StockReturnInspectionException("shop_session_required",
                    "The active ShopSession is no longer valid.", 401);

            var serviceOrderIdForLock = await db.StockReturns.AsNoTracking()
                .Where(item => item.Id == command.StockReturnId &&
                               item.CompanyId == companyId &&
                               item.ShopId == shopId)
                .Select(item => item.ServiceOrderId)
                .SingleOrDefaultAsync(cancellationToken);
            if (serviceOrderIdForLock is long linkedServiceOrderId)
            {
                var serviceOrder = await db.ServiceOrders.FromSqlInterpolated($"""
                    SELECT * FROM service_order
                    WHERE id = {linkedServiceOrderId}
                      AND company_id = {companyId}
                      AND shop_id = {shopId}
                    FOR UPDATE
                    """).SingleOrDefaultAsync(cancellationToken);
                if (serviceOrder is null)
                    throw new StockReturnInspectionException("stock_return_not_found",
                        "The StockReturn was not found in the active Shop.", 404);
            }

            var stockReturn = await db.StockReturns.FromSqlInterpolated($"""
                SELECT * FROM stock_return
                WHERE id = {command.StockReturnId} AND company_id = {companyId} AND shop_id = {shopId}
                FOR UPDATE
                """).SingleOrDefaultAsync(cancellationToken);
            if (stockReturn is null)
                throw new StockReturnInspectionException("stock_return_not_found",
                    "The StockReturn was not found in the active Shop.", 404);

            var line = await db.StockReturnLines.FromSqlInterpolated($"""
                SELECT * FROM stock_return_line
                WHERE id = {command.StockReturnLineId} AND stock_return_id = {stockReturn.Id}
                  AND company_id = {companyId} AND shop_id = {shopId}
                FOR UPDATE
                """).SingleOrDefaultAsync(cancellationToken);
            if (line is null)
                throw new StockReturnInspectionException("stock_return_line_not_found",
                    "The StockReturnLine was not found in this StockReturn.", 404);

            var disposition = command.Disposition!.Trim().ToUpperInvariant();
            if (command.RestockQuantity is <= 0 ||
                (command.RestockQuantity.HasValue && disposition != "RESTOCK"))
                throw new StockReturnInspectionException("invalid_restock_quantity",
                    "RestockQuantity must be a positive quantity and can only be supplied for RESTOCK.", 400);
            var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
                JsonSerializer.Serialize(new
                {
                    command.StockReturnId,
                    command.StockReturnLineId,
                    disposition,
                    command.RestockQuantity
                }, JsonOptions))));
            var claim = await ClaimIdempotencyAsync(shopId, line.Id, command.IdempotencyKey, hash, cancellationToken);
            if (claim is IdempotencyReplay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return JsonSerializer.Deserialize<StockReturnLineInspectionDto>(replay.Body, JsonOptions)
                    ?? throw new InvalidOperationException("The stored stock return inspection response is invalid.");
            }

            if (line.InspectionStatus != "PENDING_INSPECTION")
                throw new StockReturnInspectionException("stock_return_line_already_inspected",
                    "Only a line pending inspection can receive a disposition.", 409);

            var restockQuantity = command.RestockQuantity ?? line.QuantityReceived;
            if (restockQuantity > line.QuantityReceived)
                throw new StockReturnInspectionException("invalid_restock_quantity",
                    "RestockQuantity cannot exceed the quantity received on this line.", 400);

            long? remainderLineId = null;
            if (disposition == "RESTOCK" && restockQuantity < line.QuantityReceived)
            {
                var remainderLine = new PcHouseStore.Infrastructure.Persistence.Entities.StockReturnLineRecord
                {
                    CompanyId = line.CompanyId,
                    ShopId = line.ShopId,
                    StockReturnId = line.StockReturnId,
                    SaleId = line.SaleId,
                    ServiceOrderId = line.ServiceOrderId,
                    SaleItemId = line.SaleItemId,
                    ServiceOrderItemId = line.ServiceOrderItemId,
                    ProductCatalogItemId = line.ProductCatalogItemId,
                    SourceItemType = line.SourceItemType,
                    QuantityReceived = line.QuantityReceived - restockQuantity,
                    InspectionStatus = "PENDING_INSPECTION",
                    Notes = line.Notes
                };
                db.StockReturnLines.Add(remainderLine);
                await db.SaveChangesAsync(cancellationToken);

                line.QuantityReceived = restockQuantity;
                await db.SaveChangesAsync(cancellationToken);
                remainderLineId = remainderLine.Id;
            }

            var now = timeProvider.GetUtcNow().UtcDateTime;
            line.InspectionStatus = "INSPECTED";
            line.Disposition = disposition;
            line.InspectedByEmployeeId = actor.EmployeeId;
            line.InspectedAt = now;
            await db.SaveChangesAsync(cancellationToken);

            if (disposition == "RESTOCK")
            {
                await ApplyRestockAsync(stockReturn.Id, line, actor, now, cancellationToken);
            }

            var pendingLines = await db.StockReturnLines.CountAsync(
                item => item.StockReturnId == stockReturn.Id &&
                        item.ShopId == shopId &&
                        item.CompanyId == companyId &&
                        item.InspectionStatus == "PENDING_INSPECTION",
                cancellationToken);
            var inspectedLines = await db.StockReturnLines.CountAsync(
                item => item.StockReturnId == stockReturn.Id &&
                        item.ShopId == shopId &&
                        item.CompanyId == companyId &&
                        item.InspectionStatus == "INSPECTED",
                cancellationToken);
            var nextStatus = pendingLines == 0
                ? "DISPOSED"
                : inspectedLines > 0 ? "PARTIALLY_DISPOSED" : "RECEIVED";
            if (stockReturn.Status != nextStatus)
            {
                stockReturn.Status = nextStatus;
                await db.SaveChangesAsync(cancellationToken);
            }

            if (stockReturn.ServiceOrderId is long serviceOrderId)
            {
                var description =
                    $"Physical return {stockReturn.Id}, line {line.Id}, inspected as {disposition}.";
                var orderEvent = new ServiceOrderEventRecord
                {
                    CompanyId = companyId,
                    ServiceOrderId = serviceOrderId,
                    ShopId = shopId,
                    EmployeeId = actor.EmployeeId,
                    EventType = "STOCK_RETURN_INSPECTED",
                    Description = description,
                    PayloadJson = JsonSerializer.Serialize(new
                    {
                        stockReturnId = stockReturn.Id,
                        stockReturnLineId = line.Id,
                        disposition,
                        quantityReceived = line.QuantityReceived,
                        restockQuantity = disposition == "RESTOCK" ? line.QuantityReceived : 0,
                        remainderLineId,
                        inspectedAtUtc = now
                    }, JsonOptions),
                    OccurredAt = now
                };
                db.ServiceOrderEvents.Add(orderEvent);
                await db.SaveChangesAsync(cancellationToken);

                historyRepository.StageAppend(new ServiceOrderHistoryAppendData(
                    companyId, serviceOrderId, shopId, actor.EmployeeId, actor.EmployeeNameSnapshot,
                    "STOCK_RETURN_INSPECTED", description, now,
                    new ServiceOrderHistorySourceReference(
                        ServiceOrderHistorySourceType.ServiceOrderEvent, orderEvent.Id)));
                await db.SaveChangesAsync(cancellationToken);
            }

            var response = new StockReturnLineInspectionDto(stockReturn.Id.ToString(), line.Id.ToString(),
                line.InspectionStatus, disposition, now, actor.EmployeeId, actor.EmployeeNameSnapshot,
                remainderLineId?.ToString());
            await CompleteIdempotencyAsync(shopId, line.Id, command.IdempotencyKey,
                JsonSerializer.Serialize(response, JsonOptions), now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }
        catch (StockReturnInspectionException)
        {
            db.ChangeTracker.Clear();
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014")
        {
            db.ChangeTracker.Clear();
            throw new StockReturnInspectionException("stock_return_inspection_conflict",
                "The StockReturn or line is being changed by another request. Retry with the same Idempotency-Key.",
                409, exception);
        }
        catch (PostgresException exception) when (exception.SqlState is "23503" or "23505" or "23514" or "22003")
        {
            db.ChangeTracker.Clear();
            throw new StockReturnInspectionException("stock_return_restock_conflict",
                "The returned quantity is not eligible for restocking, exceeds the remaining consumed quantity, or conflicts with the inventory ledger.",
                409, exception);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task ApplyRestockAsync(
        long stockReturnId,
        PcHouseStore.Infrastructure.Persistence.Entities.StockReturnLineRecord line,
        ValidatedEmployee actor,
        DateTime occurredAt,
        CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        var transaction = db.Database.CurrentTransaction!.GetDbTransaction();

        await using var inventoryLookup = connection.CreateCommand();
        inventoryLookup.Transaction = transaction;
        inventoryLookup.CommandText = """
            SELECT id
            FROM shop_inventory
            WHERE shop_id = @shop_id
              AND company_id = @company_id
              AND product_catalog_item_id = @product_id
            """;
        Add(inventoryLookup, "shop_id", NpgsqlDbType.Bigint, shopSession.ShopId);
        Add(inventoryLookup, "company_id", NpgsqlDbType.Bigint, shopSession.CompanyId);
        Add(inventoryLookup, "product_id", NpgsqlDbType.Bigint, line.ProductCatalogItemId);

        var inventoryIdValue = await inventoryLookup.ExecuteScalarAsync(cancellationToken);
        if (inventoryIdValue is null or DBNull)
            throw new StockReturnInspectionException("shop_inventory_not_found",
                "No quantity-tracked ShopInventory exists for the returned product.", 409);

        var inventoryId = Convert.ToInt64(inventoryIdValue);
        await using (var movement = connection.CreateCommand())
        {
            movement.Transaction = transaction;
            movement.CommandText = """
                INSERT INTO inventory_movement
                    (company_id, shop_id, product_catalog_item_id, shop_inventory_id,
                     quantity_delta, movement_kind, employee_id, occurred_at, reason, stock_return_line_id)
                VALUES
                    (@company_id, @shop_id, @product_id, @inventory_id,
                     @quantity, 'RETURN_IN', @employee_id, @occurred_at, @reason, @stock_return_line_id)
                """;
            Add(movement, "company_id", NpgsqlDbType.Bigint, shopSession.CompanyId);
            Add(movement, "shop_id", NpgsqlDbType.Bigint, shopSession.ShopId);
            Add(movement, "product_id", NpgsqlDbType.Bigint, line.ProductCatalogItemId);
            Add(movement, "inventory_id", NpgsqlDbType.Bigint, inventoryId);
            Add(movement, "quantity", NpgsqlDbType.Integer, line.QuantityReceived);
            Add(movement, "employee_id", NpgsqlDbType.Bigint, actor.EmployeeId);
            Add(movement, "occurred_at", NpgsqlDbType.TimestampTz, occurredAt);
            Add(movement, "reason", NpgsqlDbType.Varchar,
                $"Stock return {stockReturnId} line {line.Id} inspected as RESTOCK.");
            Add(movement, "stock_return_line_id", NpgsqlDbType.Bigint, line.Id);
            await movement.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var inventoryUpdate = connection.CreateCommand();
        inventoryUpdate.Transaction = transaction;
        inventoryUpdate.CommandText = """
            UPDATE shop_inventory
            SET quantity_on_hand = quantity_on_hand + @quantity
            WHERE id = @inventory_id
              AND shop_id = @shop_id
              AND company_id = @company_id
              AND product_catalog_item_id = @product_id
            """;
        Add(inventoryUpdate, "quantity", NpgsqlDbType.Integer, line.QuantityReceived);
        Add(inventoryUpdate, "inventory_id", NpgsqlDbType.Bigint, inventoryId);
        Add(inventoryUpdate, "shop_id", NpgsqlDbType.Bigint, shopSession.ShopId);
        Add(inventoryUpdate, "company_id", NpgsqlDbType.Bigint, shopSession.CompanyId);
        Add(inventoryUpdate, "product_id", NpgsqlDbType.Bigint, line.ProductCatalogItemId);
        if (await inventoryUpdate.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new StockReturnInspectionException("shop_inventory_not_found",
                "The ShopInventory changed before the returned quantity could be restocked.", 409);
    }

    private async Task<IdempotencyClaim> ClaimIdempotencyAsync(
        long shopId, long lineId, Guid key, string hash, CancellationToken cancellationToken)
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
        Add(insert, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        Add(insert, "resource_id", NpgsqlDbType.Bigint, lineId);
        Add(insert, "idempotency_key", NpgsqlDbType.Uuid, key);
        Add(insert, "request_hash", NpgsqlDbType.Char, hash);
        Add(insert, "created_at", NpgsqlDbType.TimestampTz, timeProvider.GetUtcNow().UtcDateTime);
        if (await insert.ExecuteScalarAsync(cancellationToken) is long) return new IdempotencyClaimed();

        await using var query = connection.CreateCommand();
        query.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        query.CommandText = """
            SELECT request_hash, response_status, response_body::text
            FROM idempotency_record
            WHERE shop_id = @shop_id AND operation_code = @operation_code
              AND resource_type = @resource_type AND resource_id = @resource_id
              AND idempotency_key = @idempotency_key
            FOR UPDATE
            """;
        Add(query, "shop_id", NpgsqlDbType.Bigint, shopId);
        Add(query, "operation_code", NpgsqlDbType.Varchar, OperationCode);
        Add(query, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        Add(query, "resource_id", NpgsqlDbType.Bigint, lineId);
        Add(query, "idempotency_key", NpgsqlDbType.Uuid, key);
        await using var reader = await query.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException("The stock return inspection idempotency record could not be loaded.");
        var existingHash = reader.GetString(0).Trim();
        var responseStatus = reader.IsDBNull(1) ? (int?)null : reader.GetInt32(1);
        var responseBody = reader.IsDBNull(2) ? null : reader.GetString(2);
        await reader.DisposeAsync();
        if (!string.Equals(existingHash, hash, StringComparison.Ordinal))
            throw new StockReturnInspectionException("idempotency_key_reused",
                "This Idempotency-Key was already used for a different inspection request.", 409);
        if (responseStatus is null || responseBody is null)
            throw new StockReturnInspectionException("idempotency_request_in_progress",
                "The inspection request is still being processed. Retry with the same Idempotency-Key.", 409);
        return new IdempotencyReplay(responseBody);
    }

    private async Task CompleteIdempotencyAsync(
        long shopId, long lineId, Guid key, string body, DateTime completedAt,
        CancellationToken cancellationToken)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
            UPDATE idempotency_record
            SET response_status = 200, response_body = @body,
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
        Add(command, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        Add(command, "resource_id", NpgsqlDbType.Bigint, lineId);
        Add(command, "key", NpgsqlDbType.Uuid, key);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new InvalidOperationException("The stock return inspection idempotency record could not be completed.");
    }

    private static void Add(DbCommand command, string name, NpgsqlDbType type, object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });

    private abstract record IdempotencyClaim;
    private sealed record IdempotencyClaimed : IdempotencyClaim;
    private sealed record IdempotencyReplay(string Body) : IdempotencyClaim;
}
