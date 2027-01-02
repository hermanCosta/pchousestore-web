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
using PcHouseStore.Application.Sales.Delivery;
using PcHouseStore.Application.Security;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class SaleDeliveryRepository(
    PcHouseStoreDbContext db,
    IShopSessionContext shopSession,
    TimeProvider timeProvider) : ISaleDeliveryRepository
{
    private const string OperationCode = "SALE_DELIVERY";
    private const string ResourceType = "Sale";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<SaleDeliveryDto> DeliverAsync(
        RecordSaleDeliveryCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted, cancellationToken);
            await db.Database.ExecuteSqlRawAsync(
                "SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '15s';",
                cancellationToken);

            var companyId = shopSession.CompanyId;
            var shopId = shopSession.ShopId;
            if (!await db.Companies.AsNoTracking().AnyAsync(
                    company => company.Id == companyId && company.IsActive, cancellationToken) ||
                !await db.Shops.AsNoTracking().AnyAsync(
                    shop => shop.Id == shopId && shop.CompanyId == companyId && shop.IsActive, cancellationToken))
                throw new SaleDeliveryException(
                    "shop_session_required", "The active ShopSession is no longer valid.", 401);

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
                throw new SaleDeliveryException(
                    "sale_not_found", "The Sale was not found in the active Shop.", 404);

            var now = timeProvider.GetUtcNow().UtcDateTime;
            var requestHash = CalculateRequestHash(new { command.SaleId });
            var claim = await ClaimIdempotencyAsync(
                shopId, sale.Id, command.IdempotencyKey, requestHash, cancellationToken);
            if (claim is IdempotencyReplay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return JsonSerializer.Deserialize<SaleDeliveryDto>(replay.ResponseBody, JsonOptions)
                    ?? throw new InvalidOperationException("The stored Sale delivery response is invalid.");
            }

            if (sale.Status != "OPEN")
                throw new SaleDeliveryException(
                    "sale_not_deliverable", "Only an OPEN Sale can be delivered.", 409);

            var settledPayments = await db.PaymentTransactions.AsNoTracking()
                .Where(payment => payment.CompanyId == companyId && payment.SaleId == sale.Id &&
                                  payment.Kind == "PAYMENT" && payment.Status == "SETTLED")
                .SumAsync(payment => (decimal?)payment.AmountApplied, cancellationToken) ?? 0m;
            var balanceDue = sale.Total - settledPayments;
            if (balanceDue > 0m)
                throw new SaleDeliveryException(
                    "sale_balance_due",
                    $"The Sale must be fully settled before delivery. Outstanding balance: {balanceDue.ToString("0.00", CultureInfo.InvariantCulture)} {sale.CurrencyCode}.",
                    409);
            if (balanceDue < 0m)
                throw new SaleDeliveryException(
                    "sale_balance_mismatch",
                    "Settled payments exceed the Sale total. Reconciliation is required before delivery.",
                    409);

            await EnsureSaleStockWasConsumedAsync(sale.Id, companyId, shopId, cancellationToken);

            sale.Status = "DELIVERED";
            sale.DeliveredAt = now;
            sale.DeliveredByEmployeeId = actor.EmployeeId;
            sale.UpdatedAt = now;
            db.SaleEvents.Add(new SaleEventRecord
            {
                CompanyId = companyId,
                ShopId = shopId,
                SaleId = sale.Id,
                EmployeeId = actor.EmployeeId,
                EventType = "SALE_DELIVERED",
                OccurredAt = now,
                PayloadJson = JsonSerializer.Serialize(new
                {
                    deliveredAtUtc = now,
                    employeeNameSnapshot = actor.EmployeeNameSnapshot
                }, JsonOptions)
            });
            await db.SaveChangesAsync(cancellationToken);

            var response = new SaleDeliveryDto(
                sale.Id.ToString(CultureInfo.InvariantCulture),
                sale.Status,
                now,
                actor.EmployeeId,
                actor.EmployeeNameSnapshot);
            await CompleteIdempotencyAsync(
                shopId, sale.Id, command.IdempotencyKey,
                JsonSerializer.Serialize(response, JsonOptions), now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }
        catch (SaleDeliveryException)
        {
            db.ChangeTracker.Clear();
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014")
        {
            db.ChangeTracker.Clear();
            throw new SaleDeliveryException(
                "sale_delivery_conflict",
                "The Sale is being changed by another request. Refresh and retry with the same Idempotency-Key.",
                409, innerException: exception);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task EnsureSaleStockWasConsumedAsync(
        long saleId,
        long companyId,
        long shopId,
        CancellationToken cancellationToken)
    {
        var productItems = await db.SaleItems.AsNoTracking()
            .Where(item => item.SaleId == saleId && item.CompanyId == companyId &&
                           item.ItemKindSnapshot == "PRODUCT")
            .Select(item => new { item.Id, item.Quantity, item.RefurbishedUnitId })
            .ToListAsync(cancellationToken);
        var quantityTrackedItems = productItems.Where(item => item.RefurbishedUnitId is null).ToArray();
        var serializedItems = productItems.Where(item => item.RefurbishedUnitId.HasValue).ToArray();

        var movements = await db.InventoryMovements.AsNoTracking()
            .Where(movement => movement.SaleId == saleId && movement.CompanyId == companyId &&
                               movement.ShopId == shopId && movement.MovementKind == "SALE_CONSUMPTION")
            .GroupBy(movement => movement.SaleItemId)
            .Select(group => new
            {
                SaleItemId = group.Key,
                QuantityConsumed = group.Sum(movement => -(long)movement.QuantityDelta)
            })
            .ToListAsync(cancellationToken);

        var consumedByItem = movements
            .Where(movement => movement.SaleItemId.HasValue)
            .ToDictionary(movement => movement.SaleItemId!.Value, movement => movement.QuantityConsumed);
        if (movements.Any(movement => !movement.SaleItemId.HasValue) ||
            consumedByItem.Keys.Any(itemId => !quantityTrackedItems.Any(item => item.Id == itemId)) ||
            quantityTrackedItems.Any(item =>
                consumedByItem.GetValueOrDefault(item.Id) != item.Quantity))
            throw new SaleDeliveryException(
                "sale_stock_not_consumed",
                "Sale Product stock consumption is incomplete or inconsistent. Reconciliation is required before delivery.",
                409);

        if (serializedItems.Length > 0)
        {
            var serializedUnitIds = serializedItems.Select(item => item.RefurbishedUnitId!.Value)
                .OrderBy(id => id).ToArray();
            var serializedLines = await db.InventoryReservationLines
                .FromSqlInterpolated($"""
                    SELECT * FROM inventory_reservation_line
                    WHERE sale_id = {saleId} AND company_id = {companyId} AND shop_id = {shopId}
                      AND refurbished_unit_id = ANY({serializedUnitIds})
                      AND (quantity_reserved - quantity_consumed + quantity_reversed - quantity_released) > 0
                    ORDER BY id FOR UPDATE
                    """)
                .ToListAsync(cancellationToken);
            foreach (var item in serializedItems)
            {
                var unitId = item.RefurbishedUnitId!.Value;
                var reservation = serializedLines.SingleOrDefault(line =>
                    line.RefurbishedUnitId == unitId && line.SaleItemId == item.Id &&
                    line.QuantityReserved - line.QuantityConsumed +
                    line.QuantityReversed - line.QuantityReleased == 1);
                if (reservation is null)
                    throw new SaleDeliveryException(
                        "refurbished_unit_reservation_required",
                        "Every serialized refurbished SaleItem must have its exact physical unit actively reserved before handover.",
                        409);
                var unit = await db.RefurbishedUnits
                    .FromSqlInterpolated($"""
                        SELECT * FROM refurbished_unit
                        WHERE id = {unitId} AND company_id = {companyId}
                        FOR UPDATE
                        """)
                    .SingleOrDefaultAsync(cancellationToken);
                if (unit is null || unit.Status != "RESERVED" || unit.CurrentShopId != shopId)
                    throw new SaleDeliveryException(
                        "refurbished_unit_not_reserved",
                        "The exact refurbished unit is not RESERVED at the active Shop.",
                        409);
                reservation.QuantityConsumed = checked(reservation.QuantityConsumed + 1);
            }
            await db.SaveChangesAsync(cancellationToken);
        }

        var activeReservations = await db.InventoryReservationLines.AsNoTracking()
            .Where(line => line.SaleId == saleId && line.CompanyId == companyId && line.ShopId == shopId)
            .SumAsync(line => (int?)(line.QuantityReserved - line.QuantityConsumed +
                                     line.QuantityReversed - line.QuantityReleased), cancellationToken) ?? 0;
        if (activeReservations != 0)
            throw new SaleDeliveryException(
                "sale_reservations_still_active",
                "Active Sale stock reservations remain. Reconciliation is required before delivery.",
                409);
    }

    private async Task<IdempotencyClaim> ClaimIdempotencyAsync(
        long shopId,
        long saleId,
        Guid key,
        string hash,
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
        AddParameter(command, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(command, "operation_code", NpgsqlDbType.Varchar, OperationCode);
        AddParameter(command, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, saleId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        AddParameter(command, "request_hash", NpgsqlDbType.Char, hash);
        AddParameter(command, "created_at", NpgsqlDbType.TimestampTz, timeProvider.GetUtcNow().UtcDateTime);
        if (await command.ExecuteScalarAsync(cancellationToken) is long)
            return new IdempotencyClaimed();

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
        AddParameter(existing, "operation_code", NpgsqlDbType.Varchar, OperationCode);
        AddParameter(existing, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        AddParameter(existing, "resource_id", NpgsqlDbType.Bigint, saleId);
        AddParameter(existing, "idempotency_key", NpgsqlDbType.Uuid, key);
        await using var reader = await existing.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException("The Sale delivery idempotency claim could not be acquired or loaded.");
        var id = reader.GetInt64(0);
        var existingHash = reader.GetString(1).Trim();
        var status = reader.IsDBNull(2) ? (int?)null : reader.GetInt32(2);
        var body = reader.IsDBNull(3) ? null : reader.GetString(3);
        var expires = reader.IsDBNull(4)
            ? (DateTime?)null
            : DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc);
        await reader.DisposeAsync();

        if (expires is DateTime expiry && expiry <= timeProvider.GetUtcNow().UtcDateTime)
        {
            await using var delete = connection.CreateCommand();
            delete.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
            delete.CommandText = "DELETE FROM idempotency_record WHERE id = @id";
            AddParameter(delete, "id", NpgsqlDbType.Bigint, id);
            await delete.ExecuteNonQueryAsync(cancellationToken);
            return await ClaimIdempotencyAsync(shopId, saleId, key, hash, cancellationToken);
        }

        if (!string.Equals(existingHash, hash, StringComparison.Ordinal))
            throw new SaleDeliveryException(
                "idempotency_key_reused",
                "This Idempotency-Key was already used for a different Sale delivery request.",
                409);
        if (status is null || body is null)
            throw new SaleDeliveryException(
                "idempotency_request_in_progress",
                "The Sale delivery request is still being processed. Retry with the same Idempotency-Key.",
                409);
        return new IdempotencyReplay(body);
    }

    private async Task CompleteIdempotencyAsync(
        long shopId,
        long saleId,
        Guid key,
        string responseBody,
        DateTime completedAt,
        CancellationToken cancellationToken)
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
            AddParameter(command, "operation_code", NpgsqlDbType.Varchar, OperationCode);
            AddParameter(command, "resource_type", NpgsqlDbType.Varchar, ResourceType);
            AddParameter(command, "resource_id", NpgsqlDbType.Bigint, saleId);
            AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
            if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
                throw new InvalidOperationException("The Sale delivery idempotency claim could not be completed.");
        }
    }

    private static string CalculateRequestHash(object request) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(request, JsonOptions))));

    private static void AddParameter(DbCommand command, string name, NpgsqlDbType type, object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });

    private abstract record IdempotencyClaim;
    private sealed record IdempotencyClaimed : IdempotencyClaim;
    private sealed record IdempotencyReplay(string ResponseBody) : IdempotencyClaim;
}
