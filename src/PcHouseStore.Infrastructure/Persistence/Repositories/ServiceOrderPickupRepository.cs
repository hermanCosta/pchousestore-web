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
using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.History;
using PcHouseStore.Application.ServiceOrders.Pickup;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class ServiceOrderPickupRepository(
    PcHouseStoreDbContext dbContext,
    IServiceOrderHistoryRepository historyRepository,
    IShopSessionContext shopSession,
    TimeProvider timeProvider) : IServiceOrderPickupRepository, IServiceOrderPickupPreviewRepository
{
    private const string OperationCode = "SERVICE_ORDER_PICKUP";
    private const string ResourceType = "ServiceOrder";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<ServiceOrderPickupPreview> GetPreviewAsync(
        long serviceOrderId,
        long companyId,
        long shopId,
        CancellationToken cancellationToken = default)
    {
        var orderData = await (
            from order in dbContext.ServiceOrders.AsNoTracking()
            join customer in dbContext.Customers.AsNoTracking()
                on new { order.CustomerId, order.CompanyId } equals new { CustomerId = customer.Id, customer.CompanyId }
            join person in dbContext.People.AsNoTracking()
                on new { customer.PersonId, customer.CompanyId } equals new { PersonId = person.Id, person.CompanyId }
            join device in dbContext.Devices.AsNoTracking()
                on new { order.DeviceId, order.CompanyId } equals new { DeviceId = device.Id, device.CompanyId }
            where order.Id == serviceOrderId && order.CompanyId == companyId && order.ShopId == shopId
            select new
            {
                order.Id,
                order.DisplayNumber,
                order.Status,
                order.TechnicalOutcome,
                CustomerName = (person.FirstName + " " + person.LastName).Trim(),
                device.Brand,
                device.Model,
                device.SerialNumber,
                order.BalanceDue
            }).SingleOrDefaultAsync(cancellationToken);

        if (orderData is null)
            throw new ServiceOrderPickupException("service_order_not_found",
                "The ServiceOrder was not found in the active Shop.", 404);
        if (orderData.Status is not ("FIXED" or "NOT_FIXED") ||
            orderData.TechnicalOutcome != orderData.Status)
            throw new ServiceOrderPickupException("service_order_status_conflict",
                "Pickup is only available for a ServiceOrder with a FIXED or NOT_FIXED technical outcome.", 409);

        var reservations = orderData.Status == "NOT_FIXED"
            ? await (
                from line in dbContext.InventoryReservationLines.AsNoTracking()
                join item in dbContext.ServiceOrderItems.AsNoTracking()
                    on new { line.ServiceOrderItemId, line.ServiceOrderId, line.CompanyId }
                    equals new { ServiceOrderItemId = item.Id, item.ServiceOrderId, item.CompanyId }
                where line.ServiceOrderId == serviceOrderId &&
                      line.CompanyId == companyId &&
                      line.ShopId == shopId
                let activeQuantity = line.QuantityReserved - line.QuantityConsumed + line.QuantityReversed - line.QuantityReleased
                where activeQuantity > 0
                orderby line.Id
                select new ServiceOrderPickupReservationPreview(
                    line.Id.ToString(),
                    item.NameSnapshot,
                    activeQuantity))
                .ToListAsync(cancellationToken)
            : [];

        return new ServiceOrderPickupPreview(
            orderData.Id.ToString(),
            orderData.DisplayNumber,
            orderData.Status,
            orderData.TechnicalOutcome!,
            orderData.CustomerName,
            orderData.Brand,
            orderData.Model,
            orderData.SerialNumber,
            orderData.BalanceDue,
            reservations);
    }

    public async Task<ServiceOrderPickupResponse> PickUpAsync(
        PickUpServiceOrderCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            await dbContext.Database.ExecuteSqlRawAsync(
                "SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '15s';", cancellationToken);

            var companyId = shopSession.CompanyId;
            var shopId = shopSession.ShopId;
            var scopeValid = await dbContext.Companies.AsNoTracking().AnyAsync(x => x.Id == companyId && x.IsActive, cancellationToken) &&
                await dbContext.Shops.AsNoTracking().AnyAsync(x => x.Id == shopId && x.CompanyId == companyId && x.IsActive, cancellationToken);
            if (!scopeValid)
                throw new ServiceOrderPickupException("shop_session_required", "The active ShopSession is no longer valid.", 401);

            var requestHash = CalculateRequestHash(new
            {
                command.ServiceOrderId,
                PartUsage = command.PartUsage.OrderBy(x => x.ReservationLineId)
                    .Select(x => new { x.ReservationLineId, x.UsedQuantity }).ToArray()
            });
            var claim = await ClaimIdempotencyAsync(shopId, command.ServiceOrderId, command.IdempotencyKey, requestHash, cancellationToken);
            if (claim is IdempotencyReplay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return JsonSerializer.Deserialize<ServiceOrderPickupResponse>(replay.ResponseBody, JsonOptions)
                    ?? throw new InvalidOperationException("The stored ServiceOrder Pickup response is invalid.");
            }

            var order = await dbContext.ServiceOrders
                .FromSqlInterpolated($"""
                    SELECT * FROM service_order
                    WHERE id = {command.ServiceOrderId}
                      AND company_id = {companyId}
                      AND shop_id = {shopId}
                    FOR UPDATE
                    """)
                .SingleOrDefaultAsync(cancellationToken);
            if (order is null)
                throw new ServiceOrderPickupException("service_order_not_found",
                    "The ServiceOrder was not found in the active Shop.", 404);

            if (order.Status is not ("FIXED" or "NOT_FIXED"))
                throw new ServiceOrderPickupException("service_order_status_conflict",
                    "Pickup is only allowed when the ServiceOrder technical outcome is FIXED or NOT_FIXED.", 409);
            if (order.TechnicalOutcome != order.Status)
                throw new ServiceOrderPickupException("service_order_outcome_conflict",
                    "The ServiceOrder technical outcome is inconsistent with its lifecycle status.", 409);

            var now = timeProvider.GetUtcNow().UtcDateTime;
            var previousStatus = order.Status;
            var partResults = new List<ServiceOrderPickupPartResult>();
            var notePartsUsed = new List<string>();
            var notePartsReleased = new List<string>();

            if (previousStatus == "FIXED" && command.PartUsage.Count != 0)
                throw new ServiceOrderPickupException("fixed_pickup_stock_unchanged",
                    "Pickup from FIXED must not change or consume stock reservations.", 422);

            if (previousStatus == "NOT_FIXED")
            {
                var activeLines = await dbContext.InventoryReservationLines
                    .FromSqlInterpolated($"""
                        SELECT * FROM inventory_reservation_line
                        WHERE service_order_id = {order.Id}
                          AND company_id = {companyId}
                          AND shop_id = {shopId}
                        ORDER BY id
                        FOR UPDATE
                        """)
                    .ToListAsync(cancellationToken);

                var active = activeLines.Select(line => new
                    {
                        Line = line,
                        Quantity = line.QuantityReserved - line.QuantityConsumed + line.QuantityReversed - line.QuantityReleased
                    })
                    .Where(x => x.Quantity > 0)
                    .ToArray();

                if (command.PartUsage.Count != active.Length ||
                    active.Any(x => !command.PartUsage.Any(u => u.ReservationLineId == x.Line.Id)))
                    throw new ServiceOrderPickupException("pickup_part_usage_mismatch",
                        "Provide one used quantity, including zero, for every active reservation line.", 422);

                foreach (var reservation in active)
                {
                    var line = reservation.Line;
                    var usage = command.PartUsage.Single(x => x.ReservationLineId == line.Id);
                    if (usage.UsedQuantity > reservation.Quantity)
                        throw new ServiceOrderPickupException("pickup_usage_exceeds_reservation",
                            $"Used quantity for reservation line {line.Id} cannot exceed its remaining active reserved quantity ({reservation.Quantity}).", 422);

                    var released = reservation.Quantity - usage.UsedQuantity;
                    var inventory = await dbContext.ShopInventories
                        .FromSqlInterpolated($"""
                            SELECT * FROM shop_inventory
                            WHERE id = {line.ShopInventoryId}
                              AND shop_id = {shopId}
                              AND company_id = {companyId}
                              AND product_catalog_item_id = {line.ProductCatalogItemId}
                            FOR UPDATE
                            """)
                        .SingleOrDefaultAsync(cancellationToken);
                    if (inventory is null)
                        throw new ServiceOrderPickupException("stock_unavailable",
                            "A reserved Product inventory record could not be found in the active Shop.", 409);
                    if (inventory.QuantityOnHand < usage.UsedQuantity)
                        throw new ServiceOrderPickupException("stock_balance_insufficient",
                            "Physical stock is insufficient for the recorded Pickup consumption.", 409);

                    if (usage.UsedQuantity > 0)
                    {
                        line.QuantityConsumed = checked(line.QuantityConsumed + usage.UsedQuantity);
                        inventory.QuantityOnHand = checked(inventory.QuantityOnHand - usage.UsedQuantity);
                        dbContext.InventoryMovements.Add(new InventoryMovementRecord
                        {
                            CompanyId = companyId,
                            ShopId = shopId,
                            ProductCatalogItemId = line.ProductCatalogItemId,
                            ShopInventoryId = inventory.Id,
                            QuantityDelta = -usage.UsedQuantity,
                            MovementKind = "SERVICE_CONSUMPTION",
                            EmployeeId = actor.EmployeeId,
                            OccurredAt = now,
                            Reason = $"Service order {order.DisplayNumber} Pickup part consumption.",
                            InventoryReservationLineId = line.Id
                        });
                        notePartsUsed.Add($"{usage.UsedQuantity} unit(s) of Product {line.ProductCatalogItemId}");
                    }

                    if (released > 0)
                    {
                        line.QuantityReleased = checked(line.QuantityReleased + released);
                        notePartsReleased.Add($"{released} unit(s) of Product {line.ProductCatalogItemId}");
                    }

                    partResults.Add(new ServiceOrderPickupPartResult(
                        line.Id, reservation.Quantity, usage.UsedQuantity, released));
                }

                await dbContext.SaveChangesAsync(cancellationToken);

                // Database triggers atomically maintain ShopInventory.QuantityReserved and reservation header status.

            }

            order.Status = "PICKED";
            order.PickedAt = now;
            var description = $"Service order picked up by {actor.EmployeeNameSnapshot}.";
            if (previousStatus == "NOT_FIXED")
            {
                if (partResults.Count > 0 && notePartsUsed.Count == 0)
                    description += " All reserved parts released.";
                else if (notePartsUsed.Count > 0)
                {
                    description += $" Parts used: {string.Join(", ", notePartsUsed)}.";
                    if (notePartsReleased.Count > 0)
                        description += $" Parts released: {string.Join(", ", notePartsReleased)}.";
                }
            }

            var orderEvent = new ServiceOrderEventRecord
            {
                CompanyId = companyId,
                ServiceOrderId = order.Id,
                ShopId = shopId,
                EmployeeId = actor.EmployeeId,
                EventType = "SERVICE_ORDER_PICKED_UP",
                FromStatus = previousStatus,
                ToStatus = "PICKED",
                Description = description,
                PayloadJson = JsonSerializer.Serialize(new
                {
                    serviceOrderId = order.Id,
                    displayNumber = order.DisplayNumber,
                    fromStatus = previousStatus,
                    toStatus = "PICKED",
                    technicalOutcome = order.TechnicalOutcome,
                    pickedAtUtc = now,
                    parts = partResults
                }, JsonOptions),
                OccurredAt = now
            };
            dbContext.ServiceOrderEvents.Add(orderEvent);
            await dbContext.SaveChangesAsync(cancellationToken);

            historyRepository.StageAppend(new ServiceOrderHistoryAppendData(
                companyId, order.Id, shopId, actor.EmployeeId, actor.EmployeeNameSnapshot,
                "NOTE", description, now,
                new ServiceOrderHistorySourceReference(ServiceOrderHistorySourceType.ServiceOrderEvent, orderEvent.Id)));
            await dbContext.SaveChangesAsync(cancellationToken);

            var response = new ServiceOrderPickupResponse(
                order.Id.ToString(CultureInfo.InvariantCulture),
                order.DisplayNumber,
                previousStatus,
                order.Status,
                order.TechnicalOutcome,
                now,
                actor.EmployeeNameSnapshot,
                partResults);
            var responseJson = JsonSerializer.Serialize(response, JsonOptions);
            await CompleteIdempotencyAsync(shopId, order.Id, command.IdempotencyKey, responseJson, now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }
        catch (ServiceOrderPickupException)
        {
            dbContext.ChangeTracker.Clear();
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014")
        {
            dbContext.ChangeTracker.Clear();
            throw new ServiceOrderPickupException("pickup_conflict",
                "The ServiceOrder or stock is being changed by another request. Refresh and retry with a new Idempotency-Key.",
                409, exception);
        }
        catch
        {
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<IdempotencyClaim> ClaimIdempotencyAsync(
        long shopId, long serviceOrderId, Guid key, string requestHash, CancellationToken cancellationToken)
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
        AddParameter(command, "operation_code", NpgsqlDbType.Varchar, OperationCode);
        AddParameter(command, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, serviceOrderId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        AddParameter(command, "request_hash", NpgsqlDbType.Char, requestHash);
        AddParameter(command, "created_at", NpgsqlDbType.TimestampTz, timeProvider.GetUtcNow().UtcDateTime);
        if (await command.ExecuteScalarAsync(cancellationToken) is long)
            return new IdempotencyClaimed();

        await using var existingCommand = connection.CreateCommand();
        existingCommand.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
        existingCommand.CommandText = """
            SELECT id, request_hash, response_status, response_body::text, expires_at
            FROM idempotency_record
            WHERE shop_id = @shop_id AND operation_code = @operation_code
              AND resource_type = @resource_type AND resource_id = @resource_id
              AND idempotency_key = @idempotency_key
            FOR UPDATE
            """;
        AddParameter(existingCommand, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(existingCommand, "operation_code", NpgsqlDbType.Varchar, OperationCode);
        AddParameter(existingCommand, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        AddParameter(existingCommand, "resource_id", NpgsqlDbType.Bigint, serviceOrderId);
        AddParameter(existingCommand, "idempotency_key", NpgsqlDbType.Uuid, key);
        await using var reader = await existingCommand.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException("The Pickup idempotency claim could not be acquired or loaded.");
        var id = reader.GetInt64(0);
        var existingHash = reader.GetString(1).Trim();
        var status = reader.IsDBNull(2) ? (int?)null : reader.GetInt32(2);
        var body = reader.IsDBNull(3) ? null : reader.GetString(3);
        var expiresAt = reader.IsDBNull(4) ? (DateTime?)null : DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc);
        await reader.DisposeAsync();

        if (expiresAt is DateTime expires && expires <= timeProvider.GetUtcNow().UtcDateTime)
        {
            await using var delete = connection.CreateCommand();
            delete.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
            delete.CommandText = "DELETE FROM idempotency_record WHERE id = @id";
            AddParameter(delete, "id", NpgsqlDbType.Bigint, id);
            await delete.ExecuteNonQueryAsync(cancellationToken);
            return await ClaimIdempotencyAsync(shopId, serviceOrderId, key, requestHash, cancellationToken);
        }
        if (!string.Equals(existingHash, requestHash, StringComparison.Ordinal))
            throw new ServiceOrderPickupException("idempotency_key_reused",
                "This Idempotency-Key was already used for a different Pickup request.", 409);
        if (status is null || body is null)
            throw new ServiceOrderPickupException("idempotency_request_in_progress",
                "The Pickup request is still being processed. Retry with the same Idempotency-Key.", 409);
        return new IdempotencyReplay(body);
    }

    private async Task CompleteIdempotencyAsync(
        long shopId, long serviceOrderId, Guid key, string responseBody, DateTime completedAt,
        CancellationToken cancellationToken)
    {
        var connection = dbContext.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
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
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, serviceOrderId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new InvalidOperationException("The Pickup idempotency claim could not be completed.");
    }

    private static string CalculateRequestHash(object request) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request, JsonOptions))));

    private static void AddParameter(DbCommand command, string name, NpgsqlDbType type, object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });

    private abstract record IdempotencyClaim;
    private sealed record IdempotencyClaimed : IdempotencyClaim;
    private sealed record IdempotencyReplay(string ResponseBody) : IdempotencyClaim;
}
