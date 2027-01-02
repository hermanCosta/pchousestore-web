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
using PcHouseStore.Application.Stock.Transfers;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class StockTransferDispatchRepository(
    PcHouseStoreDbContext dbContext,
    TimeProvider timeProvider) : IStockTransferDispatchRepository
{
    private const string OperationCode = "STOCK_TRANSFER_DISPATCH";
    private const string ResourceType = "StockTransfer";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<StockTransferDispatchedDto> DispatchAsync(
        DispatchStockTransferCommand command,
        long companyId,
        long sourceShopId,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted, cancellationToken);
            await dbContext.Database.ExecuteSqlRawAsync(
                "SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '15s';", cancellationToken);

            var validSession = await dbContext.Companies.AsNoTracking()
                .AnyAsync(company => company.Id == companyId && company.IsActive, cancellationToken)
                && await dbContext.Shops.AsNoTracking().AnyAsync(shop =>
                    shop.Id == sourceShopId && shop.CompanyId == companyId && shop.IsActive,
                    cancellationToken);
            if (!validSession)
                throw new StockTransferDispatchException(
                    "shop_session_required", "The active ShopSession is no longer valid.", 401);

            var requestHash = CalculateRequestHash(command.StockTransferId);
            var claim = await ClaimIdempotencyAsync(
                sourceShopId, command.StockTransferId, command.IdempotencyKey, requestHash, cancellationToken);
            if (claim is IdempotencyReplay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return JsonSerializer.Deserialize<StockTransferDispatchedDto>(replay.ResponseBody, JsonOptions)
                    ?? throw new InvalidOperationException("The stored StockTransfer dispatch response is invalid.");
            }

            var connection = dbContext.Database.GetDbConnection();
            await using var header = CreateCommand("""
                SELECT status
                FROM stock_transfer
                WHERE id = @transfer_id AND company_id = @company_id AND source_shop_id = @source_shop_id
                FOR UPDATE
                """);
            Add(header, "transfer_id", NpgsqlDbType.Bigint, command.StockTransferId);
            Add(header, "company_id", NpgsqlDbType.Bigint, companyId);
            Add(header, "source_shop_id", NpgsqlDbType.Bigint, sourceShopId);
            var statusValue = await header.ExecuteScalarAsync(cancellationToken);
            if (statusValue is null)
                throw new StockTransferDispatchException(
                    "stock_transfer_not_found", "The StockTransfer was not found in the active Shop.", 404);

            var status = Convert.ToString(statusValue);
            if (!string.Equals(status, "DRAFT", StringComparison.Ordinal))
                throw new StockTransferDispatchException(
                    "stock_transfer_dispatch_conflict", "Only a DRAFT StockTransfer can be dispatched.", 409);

            var lines = new List<DispatchLine>();
            await using (var lineCommand = CreateCommand("""
                SELECT id, product_catalog_item_id, quantity_requested
                FROM stock_transfer_line
                WHERE transfer_id = @transfer_id AND company_id = @company_id
                ORDER BY product_catalog_item_id, id
                FOR UPDATE
                """))
            {
                Add(lineCommand, "transfer_id", NpgsqlDbType.Bigint, command.StockTransferId);
                Add(lineCommand, "company_id", NpgsqlDbType.Bigint, companyId);
                await using var reader = await lineCommand.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                    lines.Add(new DispatchLine(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt32(2)));
            }

            var serializedUnits = new List<SerializedDispatchLine>();
            await using (var unitLockCommand = CreateCommand("""
                SELECT u.id
                FROM stock_transfer_unit_line l
                JOIN refurbished_unit u
                  ON u.id = l.refurbished_unit_id AND u.company_id = l.company_id
                WHERE l.transfer_id = @transfer_id
                  AND l.company_id = @company_id
                ORDER BY u.id
                FOR UPDATE OF u
                """))
            {
                Add(unitLockCommand, "transfer_id", NpgsqlDbType.Bigint, command.StockTransferId);
                Add(unitLockCommand, "company_id", NpgsqlDbType.Bigint, companyId);
                await using var reader = await unitLockCommand.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    // Locking in ascending unit ID order is part of the serialized STOCK contract.
                }
            }

            await using (var unitLineCommand = CreateCommand("""
                SELECT l.id, l.refurbished_unit_id, u.asset_code, l.status
                FROM stock_transfer_unit_line l
                JOIN refurbished_unit u
                  ON u.id = l.refurbished_unit_id AND u.company_id = l.company_id
                WHERE l.transfer_id = @transfer_id AND l.company_id = @company_id
                ORDER BY l.refurbished_unit_id, l.id
                FOR UPDATE OF l
                """))
            {
                Add(unitLineCommand, "transfer_id", NpgsqlDbType.Bigint, command.StockTransferId);
                Add(unitLineCommand, "company_id", NpgsqlDbType.Bigint, companyId);
                await using var reader = await unitLineCommand.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    if (reader.GetString(3) != "DRAFT")
                        throw new StockTransferDispatchException(
                            "stock_transfer_unit_line_conflict",
                            "Every serialized unit line must be DRAFT before the transfer can be dispatched.",
                            409);
                    if (reader.GetString(2).Length == 0)
                        throw new StockTransferDispatchException(
                            "stock_transfer_unit_identity_invalid",
                            "A serialized unit is missing its asset identity.",
                            409);
                    serializedUnits.Add(new SerializedDispatchLine(
                        reader.GetInt64(0), reader.GetInt64(1), reader.GetString(2)));
                }
            }

            if (lines.Count == 0 && serializedUnits.Count == 0)
                throw new StockTransferDispatchException(
                    "stock_transfer_empty", "A StockTransfer without lines cannot be dispatched.", 409);

            foreach (var productGroup in lines.GroupBy(line => line.ProductCatalogItemId))
            {
                var productId = productGroup.Key;
                var requiredQuantity = productGroup.Sum(line => line.QuantityRequested);
                await using var inventory = CreateCommand("""
                    SELECT id, quantity_on_hand, quantity_reserved
                    FROM shop_inventory
                    WHERE company_id = @company_id AND shop_id = @shop_id
                      AND product_catalog_item_id = @product_id
                    FOR UPDATE
                    """);
                Add(inventory, "company_id", NpgsqlDbType.Bigint, companyId);
                Add(inventory, "shop_id", NpgsqlDbType.Bigint, sourceShopId);
                Add(inventory, "product_id", NpgsqlDbType.Bigint, productId);
                await using var reader = await inventory.ExecuteReaderAsync(cancellationToken);
                if (!await reader.ReadAsync(cancellationToken))
                    throw new StockTransferDispatchException(
                        "stock_transfer_insufficient_stock",
                        $"Product {productId} has no available stock at the source Shop.",
                        409);
                var inventoryId = reader.GetInt64(0);
                var availableQuantity = reader.GetInt32(1) - reader.GetInt32(2);
                await reader.DisposeAsync();

                if (availableQuantity < requiredQuantity)
                    throw new StockTransferDispatchException(
                        "stock_transfer_insufficient_stock",
                        $"The combined transfer quantity for Product {productId} exceeds unreserved stock at the source Shop.",
                        409);

                foreach (var line in productGroup)
                {
                    line.InventoryId = inventoryId;
                    line.AvailableQuantity = availableQuantity;
                }
            }

            var utcNow = timeProvider.GetUtcNow().UtcDateTime;
            var occurredAt = new DateTime(utcNow.Ticks - utcNow.Ticks % 10, DateTimeKind.Utc);
            foreach (var line in lines)
            {
                await using var movement = CreateCommand("""
                    INSERT INTO inventory_movement
                        (company_id, shop_id, product_catalog_item_id, shop_inventory_id,
                         quantity_delta, movement_kind, employee_id, occurred_at, reason, stock_transfer_line_id)
                    VALUES
                        (@company_id, @shop_id, @product_id, @inventory_id,
                         @quantity_delta, 'TRANSFER_OUT', @employee_id, @occurred_at,
                         'Inter-shop stock transfer dispatch', @transfer_line_id)
                    """);
                Add(movement, "company_id", NpgsqlDbType.Bigint, companyId);
                Add(movement, "shop_id", NpgsqlDbType.Bigint, sourceShopId);
                Add(movement, "product_id", NpgsqlDbType.Bigint, line.ProductCatalogItemId);
                Add(movement, "inventory_id", NpgsqlDbType.Bigint, line.InventoryId);
                Add(movement, "quantity_delta", NpgsqlDbType.Integer, -line.QuantityRequested);
                Add(movement, "employee_id", NpgsqlDbType.Bigint, actor.EmployeeId);
                Add(movement, "occurred_at", NpgsqlDbType.TimestampTz, occurredAt);
                Add(movement, "transfer_line_id", NpgsqlDbType.Bigint, line.Id);
                await movement.ExecuteNonQueryAsync(cancellationToken);
            }

            foreach (var unitLine in serializedUnits)
            {
                await using var unitUpdate = CreateCommand("""
                    UPDATE refurbished_unit
                    SET status = 'IN_TRANSIT',
                        current_shop_id = NULL,
                        updated_at = @updated_at,
                        version = version + 1
                    WHERE id = @unit_id
                      AND company_id = @company_id
                      AND current_shop_id = @source_shop_id
                      AND status = 'AVAILABLE'
                    """);
                Add(unitUpdate, "updated_at", NpgsqlDbType.TimestampTz, occurredAt);
                Add(unitUpdate, "unit_id", NpgsqlDbType.Bigint, unitLine.RefurbishedUnitId);
                Add(unitUpdate, "company_id", NpgsqlDbType.Bigint, companyId);
                Add(unitUpdate, "source_shop_id", NpgsqlDbType.Bigint, sourceShopId);
                if (await unitUpdate.ExecuteNonQueryAsync(cancellationToken) != 1)
                    throw new StockTransferDispatchException(
                        "stock_transfer_unit_unavailable",
                        $"Serialized unit {unitLine.AssetCode} is no longer AVAILABLE at the source Shop.",
                        409);

                await using var lineUpdate = CreateCommand("""
                    UPDATE stock_transfer_unit_line
                    SET status = 'DISPATCHED'
                    WHERE id = @line_id
                      AND transfer_id = @transfer_id
                      AND company_id = @company_id
                      AND status = 'DRAFT'
                    """);
                Add(lineUpdate, "line_id", NpgsqlDbType.Bigint, unitLine.Id);
                Add(lineUpdate, "transfer_id", NpgsqlDbType.Bigint, command.StockTransferId);
                Add(lineUpdate, "company_id", NpgsqlDbType.Bigint, companyId);
                if (await lineUpdate.ExecuteNonQueryAsync(cancellationToken) != 1)
                    throw new StockTransferDispatchException(
                        "stock_transfer_unit_line_conflict",
                        $"Serialized unit line {unitLine.Id} changed while dispatching.",
                        409);
            }

            await using (var completeHeader = CreateCommand("""
                UPDATE stock_transfer
                SET status = 'IN_TRANSIT',
                    dispatched_by_employee_id = COALESCE(dispatched_by_employee_id, @employee_id),
                    dispatched_at = COALESCE(dispatched_at, @dispatched_at),
                    version = version + 1
                WHERE id = @transfer_id
                  AND company_id = @company_id
                  AND source_shop_id = @source_shop_id
                  AND status = 'DRAFT'
                """))
            {
                Add(completeHeader, "employee_id", NpgsqlDbType.Bigint, actor.EmployeeId);
                Add(completeHeader, "dispatched_at", NpgsqlDbType.TimestampTz, occurredAt);
                Add(completeHeader, "transfer_id", NpgsqlDbType.Bigint, command.StockTransferId);
                Add(completeHeader, "company_id", NpgsqlDbType.Bigint, companyId);
                Add(completeHeader, "source_shop_id", NpgsqlDbType.Bigint, sourceShopId);
                if (serializedUnits.Count > 0)
                {
                    await dbContext.Database.ExecuteSqlRawAsync(
                        "SELECT set_config('app.stock_transfer_transition', 'on', TRUE);",
                        cancellationToken);
                    if (await completeHeader.ExecuteNonQueryAsync(cancellationToken) != 1)
                        throw new StockTransferDispatchException(
                            "stock_transfer_dispatch_conflict",
                            "The StockTransfer header changed before serialized dispatch completed.",
                            409);
                }
            }

            var response = new StockTransferDispatchedDto(
                command.StockTransferId,
                "IN_TRANSIT",
                occurredAt,
                actor.EmployeeId,
                actor.EmployeeNameSnapshot,
                lines.Select(line => new StockTransferDispatchedLineDto(
                    line.Id, line.ProductCatalogItemId, line.QuantityRequested)).ToArray(),
                serializedUnits.Select(unitLine => new StockTransferDispatchedUnitLineDto(
                    unitLine.Id, unitLine.RefurbishedUnitId, unitLine.AssetCode)).ToArray());

            await CompleteIdempotencyAsync(
                sourceShopId, command.StockTransferId, command.IdempotencyKey,
                JsonSerializer.Serialize(response, JsonOptions), occurredAt, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }
        catch (StockTransferDispatchException)
        {
            dbContext.ChangeTracker.Clear();
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014")
        {
            dbContext.ChangeTracker.Clear();
            throw new StockTransferDispatchException(
                "stock_transfer_dispatch_conflict",
                "The StockTransfer or inventory is being changed by another request. Retry with the same Idempotency-Key.",
                409, exception);
        }
        catch (PostgresException exception) when (
            exception.SqlState is "23503" or "23505" or "23514" or "22003")
        {
            dbContext.ChangeTracker.Clear();
            throw new StockTransferDispatchException(
                "stock_transfer_dispatch_conflict",
                "The StockTransfer could not be dispatched because its state or inventory changed.",
                409, exception);
        }
        catch
        {
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<IdempotencyClaim> ClaimIdempotencyAsync(
        long shopId, long transferId, Guid key, string requestHash, CancellationToken cancellationToken)
    {
        var connection = dbContext.Database.GetDbConnection();
        await using (var scopeLock = connection.CreateCommand())
        {
            scopeLock.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
            scopeLock.CommandText = "SELECT pg_advisory_xact_lock(hashtextextended(@lock_key, 0))";
            Add(scopeLock, "lock_key", NpgsqlDbType.Text, $"{shopId}:{OperationCode}:{key:D}");
            await scopeLock.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var existing = CreateCommand("""
            SELECT id, resource_type, resource_id, request_hash, response_body::text, expires_at
            FROM idempotency_record
            WHERE shop_id = @shop_id AND operation_code = @operation_code
              AND idempotency_key = @idempotency_key
            FOR UPDATE
            """))
        {
            Add(existing, "shop_id", NpgsqlDbType.Bigint, shopId);
            Add(existing, "operation_code", NpgsqlDbType.Varchar, OperationCode);
            Add(existing, "idempotency_key", NpgsqlDbType.Uuid, key);
            await using var reader = await existing.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                var id = reader.GetInt64(0);
                var resourceType = reader.GetString(1);
                var resourceId = reader.GetInt64(2);
                var existingHash = reader.GetString(3).Trim();
                var responseBody = reader.IsDBNull(4) ? null : reader.GetString(4);
                var expiresAt = reader.IsDBNull(5) ? (DateTime?)null
                    : DateTime.SpecifyKind(reader.GetDateTime(5), DateTimeKind.Utc);
                await reader.DisposeAsync();

                var now = timeProvider.GetUtcNow().UtcDateTime;
                if (expiresAt is DateTime expiry && expiry <= now)
                {
                    await using var delete = CreateCommand(
                        "DELETE FROM idempotency_record WHERE id = @id AND expires_at <= @now");
                    Add(delete, "id", NpgsqlDbType.Bigint, id);
                    Add(delete, "now", NpgsqlDbType.TimestampTz, now);
                    await delete.ExecuteNonQueryAsync(cancellationToken);
                }
                else
                {
                    if (resourceType != ResourceType || resourceId != transferId ||
                        existingHash != requestHash)
                        throw new StockTransferDispatchException(
                            "idempotency_key_reused",
                            "This Idempotency-Key was already used for a different StockTransfer dispatch.",
                            409);
                    if (responseBody is null)
                        throw new StockTransferDispatchException(
                            "idempotency_request_in_progress",
                            "The StockTransfer dispatch is still being processed. Retry with the same Idempotency-Key.",
                            409);
                    return new IdempotencyReplay(responseBody);
                }
            }
        }

        await using var insert = CreateCommand("""
            INSERT INTO idempotency_record
                (shop_id, operation_code, resource_type, resource_id, idempotency_key, request_hash, created_at)
            VALUES
                (@shop_id, @operation_code, @resource_type, @resource_id, @idempotency_key, @request_hash, @created_at)
            """);
        Add(insert, "shop_id", NpgsqlDbType.Bigint, shopId);
        Add(insert, "operation_code", NpgsqlDbType.Varchar, OperationCode);
        Add(insert, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        Add(insert, "resource_id", NpgsqlDbType.Bigint, transferId);
        Add(insert, "idempotency_key", NpgsqlDbType.Uuid, key);
        Add(insert, "request_hash", NpgsqlDbType.Char, requestHash);
        Add(insert, "created_at", NpgsqlDbType.TimestampTz, timeProvider.GetUtcNow().UtcDateTime);
        await insert.ExecuteNonQueryAsync(cancellationToken);
        return new IdempotencyClaimed();
    }

    private async Task CompleteIdempotencyAsync(
        long shopId, long transferId, Guid key, string responseBody,
        DateTime completedAt, CancellationToken cancellationToken)
    {
        await using var command = CreateCommand("""
            UPDATE idempotency_record
            SET response_status = 200, response_body = @response_body,
                completed_at = @completed_at, expires_at = @expires_at
            WHERE shop_id = @shop_id AND operation_code = @operation_code
              AND resource_type = @resource_type AND resource_id = @resource_id
              AND idempotency_key = @idempotency_key AND completed_at IS NULL
            """);
        Add(command, "response_body", NpgsqlDbType.Jsonb, responseBody);
        Add(command, "completed_at", NpgsqlDbType.TimestampTz, completedAt);
        Add(command, "expires_at", NpgsqlDbType.TimestampTz, completedAt.AddHours(24));
        Add(command, "shop_id", NpgsqlDbType.Bigint, shopId);
        Add(command, "operation_code", NpgsqlDbType.Varchar, OperationCode);
        Add(command, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        Add(command, "resource_id", NpgsqlDbType.Bigint, transferId);
        Add(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new InvalidOperationException("The StockTransfer dispatch idempotency claim could not be completed.");
    }

    private DbCommand CreateCommand(string commandText)
    {
        var command = dbContext.Database.GetDbConnection().CreateCommand();
        command.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = commandText;
        return command;
    }

    private static string CalculateRequestHash(long transferId) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(new { stockTransferId = transferId }, JsonOptions))));

    private static void Add(DbCommand command, string name, NpgsqlDbType type, object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });

    private sealed class DispatchLine(long id, long productCatalogItemId, int quantityRequested)
    {
        public long Id { get; } = id;
        public long ProductCatalogItemId { get; } = productCatalogItemId;
        public int QuantityRequested { get; } = quantityRequested;
        public long InventoryId { get; set; }
        public int AvailableQuantity { get; set; }
    }

    private sealed record SerializedDispatchLine(long Id, long RefurbishedUnitId, string AssetCode);

    private abstract record IdempotencyClaim;
    private sealed record IdempotencyClaimed : IdempotencyClaim;
    private sealed record IdempotencyReplay(string ResponseBody) : IdempotencyClaim;
}
