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
using PcHouseStore.Application.Sales.Stock;
using PcHouseStore.Application.Security;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class SaleStockReservationRepository(
    PcHouseStoreDbContext dbContext,
    IShopSessionContext shopSession,
    TimeProvider timeProvider) : ISaleStockReservationRepository
{
    private const string ResourceType = "Sale";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Task<SaleStockReservationResult> ReserveAsync(
        ReserveSaleStockCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(command.SaleId, "SALE_STOCK_RESERVE",
            new { command.SaleId, command.SaleItemId, command.RequestedQuantity },
            async (sale, companyId, shopId, now) =>
            {
                var item = await LockSaleItemAsync(command.SaleItemId, sale.Id, companyId, cancellationToken);
                if (item is null)
                    throw NotFound("sale_item_not_found", "The SaleItem was not found in this Sale.");
                if (item.ItemKindSnapshot != "PRODUCT")
                    throw Conflict("sale_item_not_reservable", "Only Product SaleItems can reserve quantity-tracked stock.");

                var catalogItem = await dbContext.CatalogItems.AsNoTracking().SingleOrDefaultAsync(
                    x => x.Id == item.CatalogItemId && x.CompanyId == companyId, cancellationToken);
                if (catalogItem is null || catalogItem.Kind != "PRODUCT")
                    throw Conflict("sale_item_not_reservable",
                        "The selected SaleItem is not backed by an active Product.");

                if (item.RefurbishedUnitId is long refurbishedUnitId)
                {
                    if (command.RequestedQuantity != 1 || catalogItem.InventoryTrackingMode != "SERIALIZED_UNIT")
                        throw RuleViolation("serialized_reservation_quantity_invalid",
                            "A refurbished physical unit must be reserved as exactly one unit.");
                    var unit = await dbContext.RefurbishedUnits
                        .FromSqlInterpolated($"""
                            SELECT * FROM refurbished_unit
                            WHERE id = {refurbishedUnitId} AND company_id = {companyId}
                              AND product_catalog_item_id = {item.CatalogItemId}
                            FOR UPDATE
                            """).SingleOrDefaultAsync(cancellationToken);
                    if (unit is null)
                        throw NotFound("refurbished_unit_not_found", "The exact refurbished unit linked to this SaleItem was not found.");
                    if (unit.CurrentShopId != shopId || unit.Status != "AVAILABLE")
                        throw Conflict("refurbished_unit_unavailable", "The exact refurbished unit is not AVAILABLE at the active Shop.");
                    var activeReservationExists = await dbContext.InventoryReservationLines.AnyAsync(line =>
                        line.RefurbishedUnitId == unit.Id && line.CompanyId == companyId &&
                        line.QuantityReserved > line.QuantityReleased + line.QuantityConsumed - line.QuantityReversed,
                        cancellationToken);
                    if (activeReservationExists)
                        throw Conflict("refurbished_unit_already_reserved", "The exact refurbished unit already has an active reservation.");
                    var reservation = new InventoryReservationRecord
                    {
                        CompanyId = companyId, ShopId = shopId, SaleId = sale.Id,
                        CreatedByEmployeeId = actor.EmployeeId, CreatedAt = now, Status = "ACTIVE"
                    };
                    dbContext.InventoryReservations.Add(reservation);
                    await dbContext.SaveChangesAsync(cancellationToken);
                    var line = new InventoryReservationLineRecord
                    {
                        CompanyId = companyId, ShopId = shopId, SaleId = sale.Id,
                        ReservationId = reservation.Id, SaleItemId = item.Id,
                        ProductCatalogItemId = item.CatalogItemId, RefurbishedUnitId = unit.Id,
                        SourceItemType = "PRODUCT", QuantityRequested = 1, QuantityReserved = 1
                    };
                    dbContext.InventoryReservationLines.Add(line);
                    unit.Status = "RESERVED";
                    unit.UpdatedAt = now;
                    unit.Version++;
                    await dbContext.SaveChangesAsync(cancellationToken);
                    await AppendSaleEventAsync(sale, actor, "SALE_STOCK_RESERVED", now, new
                    {
                        saleItemId = item.Id, refurbishedUnitId = unit.Id,
                        reservationId = reservation.Id, reservationLineId = line.Id,
                        requestedQuantity = 1, reservedQuantity = 1,
                        activeReservedQuantity = 1, remainingSaleQuantity = 0
                    }, cancellationToken);
                    return new SaleStockReservationResult(
                        sale.Id.ToString(CultureInfo.InvariantCulture),
                        item.Id.ToString(CultureInfo.InvariantCulture), 1, 1, 0,
                        reservation.Id.ToString(CultureInfo.InvariantCulture),
                        line.Id.ToString(CultureInfo.InvariantCulture));
                }

                if (catalogItem.InventoryTrackingMode != "QUANTITY")
                    throw Conflict("sale_item_not_quantity_tracked",
                        "The selected SaleItem is not backed by quantity-tracked stock.");

                var committed = await dbContext.InventoryReservationLines
                    .Where(line => line.SaleItemId == item.Id && line.SaleId == sale.Id &&
                                   line.CompanyId == companyId && line.ShopId == shopId)
                    .Select(line => line.QuantityReserved - line.QuantityReleased)
                    .SumAsync(cancellationToken);
                var remainingSaleQuantity = Math.Max(item.Quantity - committed, 0);
                if (remainingSaleQuantity == 0)
                    throw Conflict("sale_item_fully_reserved",
                        "The SaleItem quantity is already fully reserved or consumed.");
                if (command.RequestedQuantity > remainingSaleQuantity)
                    throw RuleViolation("reservation_exceeds_sale_item_quantity",
                        "Requested quantity exceeds the SaleItem quantity that is not already committed.");

                var inventory = await dbContext.ShopInventories
                    .FromSqlInterpolated($"""
                        SELECT * FROM shop_inventory
                        WHERE shop_id = {shopId}
                          AND company_id = {companyId}
                          AND product_catalog_item_id = {item.CatalogItemId}
                        FOR UPDATE
                        """)
                    .SingleOrDefaultAsync(cancellationToken);
                if (inventory is null)
                    throw Conflict("stock_unavailable",
                        "No quantity-tracked stock record exists for this Product in the active Shop.");

                var available = Math.Max(inventory.QuantityOnHand - inventory.QuantityReserved, 0);
                if (available == 0)
                    throw Conflict("stock_unavailable", "No unreserved stock is currently available for this Product.");

                var allocated = Math.Min(command.RequestedQuantity, available);
                var reservation = new InventoryReservationRecord
                {
                    CompanyId = companyId,
                    ShopId = shopId,
                    SaleId = sale.Id,
                    CreatedByEmployeeId = actor.EmployeeId,
                    CreatedAt = now,
                    Status = "ACTIVE"
                };
                dbContext.InventoryReservations.Add(reservation);
                await dbContext.SaveChangesAsync(cancellationToken);

                var line = new InventoryReservationLineRecord
                {
                    CompanyId = companyId,
                    ShopId = shopId,
                    SaleId = sale.Id,
                    ReservationId = reservation.Id,
                    SaleItemId = item.Id,
                    ProductCatalogItemId = item.CatalogItemId,
                    ShopInventoryId = inventory.Id,
                    SourceItemType = "PRODUCT",
                    QuantityRequested = command.RequestedQuantity,
                    QuantityReserved = allocated
                };
                dbContext.InventoryReservationLines.Add(line);
                await dbContext.SaveChangesAsync(cancellationToken);

                var active = checked(committed + allocated);
                await AppendSaleEventAsync(sale, actor, "SALE_STOCK_RESERVED", now, new
                {
                    saleItemId = item.Id,
                    reservationId = reservation.Id,
                    reservationLineId = line.Id,
                    requestedQuantity = command.RequestedQuantity,
                    reservedQuantity = allocated,
                    activeReservedQuantity = active,
                    remainingSaleQuantity = Math.Max(item.Quantity - active, 0)
                }, cancellationToken);

                return new SaleStockReservationResult(
                    sale.Id.ToString(CultureInfo.InvariantCulture),
                    item.Id.ToString(CultureInfo.InvariantCulture),
                    allocated,
                    active,
                    Math.Max(available - allocated, 0),
                    reservation.Id.ToString(CultureInfo.InvariantCulture),
                    line.Id.ToString(CultureInfo.InvariantCulture));
            }, command.IdempotencyKey, actor, cancellationToken);

    public Task<SaleStockReservationResult> ReleaseAsync(
        ReleaseSaleStockCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(command.SaleId, "SALE_STOCK_RELEASE",
            new { command.SaleId, command.SaleItemId, command.Quantity },
            async (sale, companyId, shopId, now) =>
            {
                var item = await LockSaleItemAsync(command.SaleItemId, sale.Id, companyId, cancellationToken);
                if (item is null)
                    throw NotFound("sale_item_not_found", "The SaleItem was not found in this Sale.");
                if (item.ItemKindSnapshot != "PRODUCT")
                    throw Conflict("sale_item_not_reservable", "Only Product SaleItems can release stock reservations.");

                if (item.RefurbishedUnitId is long refurbishedUnitId)
                {
                    if (command.Quantity != 1)
                        throw RuleViolation("serialized_release_quantity_invalid",
                            "A refurbished physical unit reservation must be released as exactly one unit.");
                    var line = await dbContext.InventoryReservationLines
                        .FromSqlInterpolated($"""
                            SELECT * FROM inventory_reservation_line
                            WHERE sale_id = {sale.Id} AND sale_item_id = {item.Id}
                              AND refurbished_unit_id = {refurbishedUnitId}
                              AND company_id = {companyId} AND shop_id = {shopId}
                            ORDER BY id FOR UPDATE
                            """).SingleOrDefaultAsync(cancellationToken);
                    if (line is null || line.QuantityReserved - line.QuantityReleased -
                        line.QuantityConsumed + line.QuantityReversed <= 0)
                        throw RuleViolation("release_exceeds_active_reservation",
                            "The exact refurbished unit has no active reservation to release.");
                    var unit = await dbContext.RefurbishedUnits
                        .FromSqlInterpolated($"""
                            SELECT * FROM refurbished_unit
                            WHERE id = {refurbishedUnitId} AND company_id = {companyId}
                            FOR UPDATE
                            """).SingleOrDefaultAsync(cancellationToken);
                    if (unit is null || unit.CurrentShopId != shopId || unit.Status != "RESERVED")
                        throw Conflict("refurbished_unit_reservation_state_conflict",
                            "The exact refurbished unit is no longer in the expected RESERVED state.");
                    line.QuantityReleased = checked(line.QuantityReleased + 1);
                    unit.Status = "AVAILABLE";
                    unit.UpdatedAt = now;
                    unit.Version++;
                    await dbContext.SaveChangesAsync(cancellationToken);
                    await AppendSaleEventAsync(sale, actor, "SALE_STOCK_RESERVATION_RELEASED", now, new
                    {
                        saleItemId = item.Id, refurbishedUnitId = unit.Id,
                        reservationLineId = line.Id, releasedQuantity = 1,
                        remainingActiveReservedQuantity = 0, committedQuantity = 0
                    }, cancellationToken);
                    return new SaleStockReservationResult(
                        sale.Id.ToString(CultureInfo.InvariantCulture),
                        item.Id.ToString(CultureInfo.InvariantCulture), 0, 0, 0,
                        line.ReservationId.ToString(CultureInfo.InvariantCulture),
                        line.Id.ToString(CultureInfo.InvariantCulture), 1);
                }

                var lines = await dbContext.InventoryReservationLines
                    .FromSqlInterpolated($"""
                        SELECT * FROM inventory_reservation_line
                        WHERE sale_id = {sale.Id}
                          AND sale_item_id = {item.Id}
                          AND company_id = {companyId}
                          AND shop_id = {shopId}
                        ORDER BY id
                        FOR UPDATE
                        """)
                    .ToListAsync(cancellationToken);
                var active = lines.Sum(line =>
                    line.QuantityReserved - line.QuantityConsumed + line.QuantityReversed - line.QuantityReleased);
                if (command.Quantity > active)
                    throw RuleViolation("release_exceeds_active_reservation",
                        "Release quantity cannot exceed the remaining active reserved quantity.");

                var toRelease = command.Quantity;
                foreach (var line in lines)
                {
                    if (toRelease == 0) break;
                    var releasable = line.QuantityReserved - line.QuantityConsumed +
                                     line.QuantityReversed - line.QuantityReleased;
                    if (releasable <= 0) continue;
                    var release = Math.Min(releasable, toRelease);
                    line.QuantityReleased = checked(line.QuantityReleased + release);
                    toRelease -= release;
                }
                await dbContext.SaveChangesAsync(cancellationToken);

                var committed = lines.Sum(line => line.QuantityReserved - line.QuantityReleased);
                var inventoryId = lines.Select(line => line.ShopInventoryId).FirstOrDefault();
                var inventory = inventoryId == 0 ? null : await dbContext.ShopInventories.AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == inventoryId && x.ShopId == shopId &&
                                               x.CompanyId == companyId, cancellationToken);
                var available = inventory is null
                    ? 0
                    : Math.Max(inventory.QuantityOnHand - inventory.QuantityReserved, 0);

                await AppendSaleEventAsync(sale, actor, "SALE_STOCK_RESERVATION_RELEASED", now, new
                {
                    saleItemId = item.Id,
                    releasedQuantity = command.Quantity,
                    remainingActiveReservedQuantity = active - command.Quantity,
                    committedQuantity = committed
                }, cancellationToken);

                return new SaleStockReservationResult(
                    sale.Id.ToString(CultureInfo.InvariantCulture),
                    item.Id.ToString(CultureInfo.InvariantCulture),
                    0,
                    active - command.Quantity,
                    available,
                    ReleasedQuantity: command.Quantity);
            }, command.IdempotencyKey, actor, cancellationToken);

    private async Task<SaleStockReservationResult> ExecuteAsync(
        long saleId,
        string operationCode,
        object request,
        Func<SaleRecord, long, long, DateTime, Task<SaleStockReservationResult>> operation,
        Guid idempotencyKey,
        ValidatedEmployee actor,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted, cancellationToken);
            await dbContext.Database.ExecuteSqlRawAsync(
                "SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '15s';", cancellationToken);

            var companyId = shopSession.CompanyId;
            var shopId = shopSession.ShopId;
            var scopeValid =
                await dbContext.Companies.AsNoTracking().AnyAsync(x => x.Id == companyId && x.IsActive, cancellationToken) &&
                await dbContext.Shops.AsNoTracking().AnyAsync(x =>
                    x.Id == shopId && x.CompanyId == companyId && x.IsActive, cancellationToken);
            if (!scopeValid)
                throw new SaleStockReservationException("shop_session_required",
                    "The active ShopSession is no longer valid.", 401);

            var requestHash = CalculateRequestHash(request);
            var claim = await ClaimIdempotencyAsync(shopId, saleId, operationCode, idempotencyKey,
                requestHash, cancellationToken);
            if (claim is IdempotencyClaim.Replay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return JsonSerializer.Deserialize<SaleStockReservationResult>(replay.ResponseBody, JsonOptions)
                    ?? throw new InvalidOperationException("The stored Sale stock response is invalid.");
            }

            var sale = await dbContext.Sales
                .FromSqlInterpolated($"""
                    SELECT * FROM sale
                    WHERE id = {saleId}
                      AND company_id = {companyId}
                      AND shop_id = {shopId}
                    FOR UPDATE
                    """)
                .SingleOrDefaultAsync(cancellationToken);
            if (sale is null)
                throw NotFound("sale_not_found", "The Sale was not found in the active Shop.");
            if (sale.Status != "OPEN")
                throw Conflict("sale_not_reservable", "Stock reservations can only be changed for an OPEN Sale.");

            var settledPayments = await dbContext.PaymentTransactions.AsNoTracking()
                .Where(payment => payment.CompanyId == companyId && payment.SaleId == sale.Id &&
                                  payment.Kind == "PAYMENT" && payment.Status == "SETTLED")
                .SumAsync(payment => (decimal?)payment.AmountApplied, cancellationToken) ?? 0m;
            if (settledPayments >= sale.Total)
                throw Conflict("sale_already_settled",
                    "Stock reservations cannot be changed after the Sale has been fully settled.");

            var now = timeProvider.GetUtcNow().UtcDateTime;
            var result = await operation(sale, companyId, shopId, now);
            var response = JsonSerializer.Serialize(result, JsonOptions);
            await CompleteIdempotencyAsync(shopId, saleId, operationCode, idempotencyKey,
                response, 200, now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch (SaleStockReservationException)
        {
            dbContext.ChangeTracker.Clear();
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014")
        {
            dbContext.ChangeTracker.Clear();
            throw new SaleStockReservationException("stock_operation_conflict",
                "The Sale or stock is being changed by another request. Retry with the same Idempotency-Key.",
                409, exception);
        }
        catch
        {
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    private Task<SaleItemRecord?> LockSaleItemAsync(
        long saleItemId,
        long saleId,
        long companyId,
        CancellationToken cancellationToken) =>
        dbContext.SaleItems
            .FromSqlInterpolated($"""
                SELECT * FROM sale_item
                WHERE id = {saleItemId}
                  AND sale_id = {saleId}
                  AND company_id = {companyId}
                FOR UPDATE
                """)
            .SingleOrDefaultAsync(cancellationToken);

    private async Task AppendSaleEventAsync(
        SaleRecord sale,
        ValidatedEmployee actor,
        string eventType,
        DateTime now,
        object payload,
        CancellationToken cancellationToken)
    {
        dbContext.SaleEvents.Add(new SaleEventRecord
        {
            CompanyId = sale.CompanyId,
            ShopId = sale.ShopId,
            SaleId = sale.Id,
            EmployeeId = actor.EmployeeId,
            EventType = eventType,
            OccurredAt = now,
            PayloadJson = JsonSerializer.Serialize(payload, JsonOptions)
        });
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task<IdempotencyClaim> ClaimIdempotencyAsync(
        long shopId,
        long saleId,
        string operationCode,
        Guid key,
        string requestHash,
        CancellationToken cancellationToken)
    {
        var connection = dbContext.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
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
        AddParameter(command, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, saleId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        AddParameter(command, "request_hash", NpgsqlDbType.Char, requestHash);
        AddParameter(command, "created_at", NpgsqlDbType.TimestampTz, timeProvider.GetUtcNow().UtcDateTime);
        if (await command.ExecuteScalarAsync(cancellationToken) is long)
            return new IdempotencyClaim.Claimed();

        var existing = await LoadExistingIdempotencyAsync(shopId, saleId, operationCode, key, cancellationToken);
        if (existing is null)
            throw new InvalidOperationException("The Sale stock idempotency claim could not be acquired or loaded.");
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (existing.ExpiresAt is DateTime expiresAt && expiresAt <= now)
        {
            await using var delete = connection.CreateCommand();
            delete.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
            delete.CommandText = "DELETE FROM idempotency_record WHERE id = @id AND expires_at <= @now";
            AddParameter(delete, "id", NpgsqlDbType.Bigint, existing.Id);
            AddParameter(delete, "now", NpgsqlDbType.TimestampTz, now);
            await delete.ExecuteNonQueryAsync(cancellationToken);
            return await ClaimIdempotencyAsync(shopId, saleId, operationCode, key, requestHash, cancellationToken);
        }
        if (!string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal))
            throw new SaleStockReservationException("idempotency_key_reused",
                "This Idempotency-Key was already used for a different Sale stock request.", 409);
        if (existing.ResponseStatus is null || existing.ResponseBody is null)
            throw new SaleStockReservationException("idempotency_request_in_progress",
                "The request is still being processed. Retry with the same Idempotency-Key.", 409);
        return new IdempotencyClaim.Replay(existing.ResponseStatus.Value, existing.ResponseBody);
    }

    private async Task<ExistingIdempotency?> LoadExistingIdempotencyAsync(
        long shopId,
        long saleId,
        string operationCode,
        Guid key,
        CancellationToken cancellationToken)
    {
        var connection = dbContext.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
            SELECT id, request_hash, response_status, response_body::text, expires_at
            FROM idempotency_record
            WHERE shop_id = @shop_id AND operation_code = @operation_code
              AND resource_type = @resource_type AND resource_id = @resource_id
              AND idempotency_key = @idempotency_key
            FOR UPDATE
            """;
        AddParameter(command, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(command, "operation_code", NpgsqlDbType.Varchar, operationCode);
        AddParameter(command, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, saleId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        return new ExistingIdempotency(reader.GetInt64(0), reader.GetString(1).Trim(),
            reader.IsDBNull(2) ? null : reader.GetInt32(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.IsDBNull(4) ? null : DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc));
    }

    private async Task CompleteIdempotencyAsync(
        long shopId,
        long saleId,
        string operationCode,
        Guid key,
        string responseBody,
        int responseStatus,
        DateTime completedAt,
        CancellationToken cancellationToken)
    {
        var connection = dbContext.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
            UPDATE idempotency_record
            SET response_status = @response_status, response_body = @response_body,
                completed_at = @completed_at, expires_at = @expires_at
            WHERE shop_id = @shop_id AND operation_code = @operation_code
              AND resource_type = @resource_type AND resource_id = @resource_id
              AND idempotency_key = @idempotency_key AND completed_at IS NULL
            """;
        AddParameter(command, "response_status", NpgsqlDbType.Integer, responseStatus);
        AddParameter(command, "response_body", NpgsqlDbType.Jsonb, responseBody);
        AddParameter(command, "completed_at", NpgsqlDbType.TimestampTz, completedAt);
        AddParameter(command, "expires_at", NpgsqlDbType.TimestampTz, completedAt.AddHours(24));
        AddParameter(command, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(command, "operation_code", NpgsqlDbType.Varchar, operationCode);
        AddParameter(command, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, saleId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new InvalidOperationException("The Sale stock idempotency claim could not be completed.");
    }

    private static string CalculateRequestHash(object request) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request, JsonOptions))));

    private static void AddParameter(DbCommand command, string name, NpgsqlDbType type, object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });

    private static SaleStockReservationException NotFound(string code, string message) =>
        new(code, message, 404);

    private static SaleStockReservationException Conflict(string code, string message) =>
        new(code, message, 409);

    private static SaleStockReservationException RuleViolation(string code, string message) =>
        new(code, message, 422);

    private sealed record ExistingIdempotency(
        long Id, string RequestHash, int? ResponseStatus, string? ResponseBody, DateTime? ExpiresAt);

    private abstract record IdempotencyClaim
    {
        public sealed record Claimed : IdempotencyClaim;
        public sealed record Replay(int ResponseStatus, string ResponseBody) : IdempotencyClaim;
    }
}
