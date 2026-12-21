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
using PcHouseStore.Application.ServiceOrders.Edit;
using PcHouseStore.Application.ServiceOrders.History;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class ServiceOrderEditRepository(
    PcHouseStoreDbContext db,
    IServiceOrderHistoryRepository history,
    IShopSessionContext shopSession,
    TimeProvider timeProvider) : IServiceOrderEditRepository
{
    private const string OperationCode = "SERVICE_ORDER_EDIT";
    private const string ResourceType = "ServiceOrder";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<ServiceOrderEditResult> EditAsync(
        EditServiceOrderCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            await db.Database.ExecuteSqlRawAsync(
                "SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '15s';", cancellationToken);

            var companyId = shopSession.CompanyId;
            var shopId = shopSession.ShopId;
            var scopeValid = await db.Companies.AsNoTracking().AnyAsync(x => x.Id == companyId && x.IsActive, cancellationToken) &&
                             await db.Shops.AsNoTracking().AnyAsync(x => x.Id == shopId && x.CompanyId == companyId && x.IsActive, cancellationToken);
            if (!scopeValid)
                throw new ServiceOrderEditException("shop_session_required", "The active ShopSession is no longer valid.", 401);

            var requestHash = CalculateRequestHash(command);
            var claim = await ClaimIdempotencyAsync(shopId, command.ServiceOrderId, command.IdempotencyKey, requestHash, cancellationToken);
            if (claim is IdempotencyClaim.Replay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return new ServiceOrderEditResult(replay.ResponseStatus,
                    JsonSerializer.Deserialize<ServiceOrderEditedDto>(replay.ResponseBody, JsonOptions)
                    ?? throw new InvalidOperationException("The stored ServiceOrder edit response is invalid."));
            }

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
                throw new ServiceOrderEditException("service_order_not_found",
                    "The ServiceOrder was not found in the active Shop.", 404);
            if (order.Status is not ("CREATED" or "IN_PROGRESS" or "AWAITING_PARTS"))
                throw new ServiceOrderEditException("service_order_edit_not_allowed",
                    $"A ServiceOrder in {order.Status} status cannot be edited.", 409);

            var existingLines = await db.ServiceOrderItems
                .Where(x => x.CompanyId == companyId && x.ServiceOrderId == order.Id)
                .OrderBy(x => x.Id).ToListAsync(cancellationToken);
            var activeLines = existingLines.Where(x => x.RemovedAt is null).ToArray();
            var existingFaults = await db.ServiceOrderFaults
                .Where(x => x.ServiceOrderId == order.Id).OrderBy(x => x.Id).ToListAsync(cancellationToken);
            var activeFaults = existingFaults.Where(x => x.RemovedAt is null).ToArray();

            var previousDevice = await db.Devices.AsNoTracking()
                .SingleAsync(x => x.Id == order.DeviceId && x.CompanyId == companyId, cancellationToken);
            DeviceRecord editedDevice;
            if (command.DeviceId is long selectedDeviceId)
            {
                var selectedDevice = await db.Devices.AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == selectedDeviceId && x.CompanyId == companyId, cancellationToken);
                if (selectedDevice is null || (!selectedDevice.IsActive && selectedDevice.Id != order.DeviceId))
                    throw new ServiceOrderEditException("device_not_selectable",
                        "The selected Device was not found or is inactive in this Company.", 422);
                editedDevice = selectedDevice;
            }
            else
            {
                editedDevice = new DeviceRecord
                {
                    CompanyId = companyId,
                    Brand = command.NewDeviceBrand!,
                    Model = command.NewDeviceModel!,
                    SerialNumber = command.NewDeviceSerialNumber!,
                    IsActive = true
                };
                db.Devices.Add(editedDevice);
                await db.SaveChangesAsync(cancellationToken);
            }
            var deviceId = editedDevice.Id;

            var faultIds = command.FaultIds!.Distinct().ToArray();
            var faults = await db.Faults.AsNoTracking()
                .Where(x => faultIds.Contains(x.Id) && x.CompanyId == companyId)
                .ToListAsync(cancellationToken);
            if (faults.Count != faultIds.Length ||
                faults.Any(fault => !fault.IsActive && !activeFaults.Any(current => current.FaultId == fault.Id)))
                throw new ServiceOrderEditException("fault_not_selectable",
                    "One or more selected Faults were not found or cannot be newly linked because they are inactive.", 422);

            var submittedLines = command.Lines!;
            var catalogueIds = submittedLines.Select(x => x.CatalogItemId).Distinct().ToArray();
            var catalogueItems = await db.CatalogItems.AsNoTracking()
                .Where(x => catalogueIds.Contains(x.Id) && x.CompanyId == companyId)
                .ToListAsync(cancellationToken);
            if (catalogueItems.Count != catalogueIds.Length)
                throw new ServiceOrderEditException("catalogue_item_not_selectable",
                    "One or more Product or Service catalogue items were not found in this Company.", 422);
            var catalogueById = catalogueItems.ToDictionary(x => x.Id);
            if (submittedLines.Any(line =>
                !catalogueById[line.CatalogItemId].IsActive &&
                !activeLines.Any(current => current.Id == line.Id && current.CatalogItemId == line.CatalogItemId)))
                throw new ServiceOrderEditException("catalogue_item_not_selectable",
                    "Inactive catalogue items cannot be added or newly assigned to a ServiceOrder line.", 422);

            var requiresBadSector = submittedLines.Any(line =>
                catalogueById[line.CatalogItemId].Kind == "SERVICE" &&
                catalogueById[line.CatalogItemId].RequiresBadSectorCount);
            if (requiresBadSector && command.BadSector is null)
                throw new ServiceOrderEditException("bad_sector_required",
                    "Bad-sector count is required for a selected Service.", 422);

            var currentById = activeLines.ToDictionary(x => x.Id);
            foreach (var line in submittedLines.Where(x => x.Id.HasValue))
            {
                if (!currentById.ContainsKey(line.Id!.Value))
                    throw new ServiceOrderEditException("service_order_line_not_found",
                        "An existing line does not belong to this active ServiceOrder.", 422);
            }

            var desiredLineIds = submittedLines.Where(x => x.Id.HasValue).Select(x => x.Id!.Value).ToHashSet();
            var linesToRemove = activeLines.Where(x => !desiredLineIds.Contains(x.Id)).ToArray();
            var lineChanges = new List<object>();
            var prepared = new List<PreparedLine>(submittedLines.Count);
            decimal subtotal = 0m;
            foreach (var input in submittedLines)
            {
                var catalogue = catalogueById[input.CatalogItemId];
                if (catalogue.Kind == "SERVICE" && input.Quantity != 1)
                    throw new ServiceOrderEditException("service_quantity_must_be_one", "Service quantity must be exactly one.", 422);
                if (catalogue.Kind == "PRODUCT" && input.Quantity <= 0)
                    throw new ServiceOrderEditException("product_quantity_must_be_positive", "Product quantity must be a positive whole number.", 422);
                decimal lineTotal;
                try
                {
                    var gross = checked(input.UnitPrice * input.Quantity);
                    if (input.Discount > gross)
                        throw new ServiceOrderEditException("discount_exceeds_line_amount",
                            "Discount cannot exceed the pre-discount line amount.", 422);
                    lineTotal = checked(gross - input.Discount);
                    subtotal = checked(subtotal + lineTotal);
                }
                catch (OverflowException exception)
                {
                    throw new ServiceOrderEditException("amount_out_of_range",
                        "The calculated ServiceOrder amount is outside the supported monetary range.", 422,
                        innerException: exception);
                }
                if (lineTotal >= 100000000000000000m || subtotal >= 100000000000000000m)
                    throw new ServiceOrderEditException("amount_out_of_range",
                        "The calculated ServiceOrder amount is outside the supported monetary range.", 422);
                prepared.Add(new PreparedLine(input, catalogue, lineTotal));
            }

            var hasReservation = await db.InventoryReservationLines.AsNoTracking()
                .AnyAsync(x => x.ServiceOrderId == order.Id && x.CompanyId == companyId, cancellationToken);
            var hasPaymentOrDepositApplication =
                await db.PaymentTransactions.AsNoTracking().AnyAsync(
                    x => x.ServiceOrderId == order.Id && x.Kind == "PAYMENT", cancellationToken) ||
                await db.DepositApplications.AsNoTracking().AnyAsync(
                    x => x.ServiceOrderId == order.Id, cancellationToken);
            var lineEditsLocked = hasReservation || hasPaymentOrDepositApplication;
            var lineChangesExist = linesToRemove.Length > 0 ||
                                   prepared.Any(x => x.Input.Id is null ||
                                       !LineMatches(currentById[x.Input.Id.Value], x));
            if (lineEditsLocked && lineChangesExist)
                throw new ServiceOrderEditException("service_order_lines_locked",
                    "Product and Service lines cannot be changed after the first stock reservation or recorded payment.", 409);

            var requirements = await db.ServicePartRequirements.AsNoTracking()
                .Where(x => x.ServiceOrderId == order.Id && x.CancelledAt == null)
                .ToListAsync(cancellationToken);
            foreach (var requirement in requirements)
            {
                var submitted = prepared.SingleOrDefault(x => x.Input.Id == requirement.ServiceOrderItemId);
                if (submitted is null ||
                    submitted.Input.CatalogItemId != requirement.ProductCatalogItemId ||
                    submitted.Input.Quantity < requirement.RequiredQuantity)
                    throw new ServiceOrderEditException("service_order_part_requirement_conflict",
                        "A Product line linked to an active part requirement cannot be removed, replaced or reduced below its required quantity. Update or cancel the requirement first.", 409);
            }

            var now = timeProvider.GetUtcNow().UtcDateTime;
            var previousDeviceId = order.DeviceId;
            var previousBadSector = order.BadSector;
            var previousTotal = order.Total;
            var previousBalanceDue = order.BalanceDue;
            var before = new
            {
                device = new
                {
                    id = previousDevice.Id,
                    previousDevice.Brand,
                    previousDevice.Model,
                    previousDevice.SerialNumber
                },
                badSector = previousBadSector,
                total = previousTotal,
                balanceDue = previousBalanceDue,
                faults = activeFaults.Select(x => new { x.Id, x.FaultId, x.DescriptionSnapshot }).ToArray(),
                lines = activeLines.Select(x => new { x.Id, x.CatalogItemId, x.ItemType, x.NameSnapshot, x.Quantity, x.UnitPrice, x.Discount, x.LineTotal }).ToArray()
            };

            order.DeviceId = deviceId;
            order.BadSector = command.BadSector;

            foreach (var line in linesToRemove)
            {
                line.RemovedAt = now;
                lineChanges.Add(new { action = "REMOVED", id = line.Id, before = new { line.CatalogItemId, line.ItemType, line.Quantity, line.UnitPrice, line.Discount, line.LineTotal } });
            }

            foreach (var item in prepared)
            {
                var input = item.Input;
                if (input.Id is long existingId)
                {
                    var row = currentById[existingId];
                    if (!LineMatches(row, item))
                    {
                        lineChanges.Add(new
                        {
                            action = "UPDATED",
                            id = row.Id,
                            before = new { row.CatalogItemId, row.ItemType, row.NameSnapshot, row.DescriptionSnapshot, row.Quantity, row.UnitPrice, row.Discount, row.LineTotal },
                            after = new { catalogItemId = item.Catalogue.Id, itemType = item.Catalogue.Kind, name = item.Catalogue.Name, description = item.Catalogue.ServiceDescription, input.Quantity, input.UnitPrice, input.Discount, item.LineTotal }
                        });
                        var catalogueChanged = row.CatalogItemId != item.Catalogue.Id;
                        row.CatalogItemId = item.Catalogue.Id;
                        row.ItemType = item.Catalogue.Kind;
                        if (catalogueChanged)
                        {
                            row.NameSnapshot = item.Catalogue.Name;
                            row.DescriptionSnapshot = item.Catalogue.ServiceDescription;
                        }
                        row.Quantity = input.Quantity;
                        row.UnitPrice = input.UnitPrice;
                        row.Discount = input.Discount;
                        row.TaxableAmount = item.LineTotal;
                        row.TaxCodeSnapshot = null;
                        row.TaxRateSnapshot = null;
                        row.TaxAmount = 0m;
                        row.LineTotal = item.LineTotal;
                    }
                }
                else
                {
                    var row = new ServiceOrderItemRecord
                    {
                        CompanyId = companyId,
                        ServiceOrderId = order.Id,
                        CatalogItemId = item.Catalogue.Id,
                        ItemType = item.Catalogue.Kind,
                        NameSnapshot = item.Catalogue.Name,
                        DescriptionSnapshot = item.Catalogue.ServiceDescription,
                        Quantity = input.Quantity,
                        UnitPrice = input.UnitPrice,
                        Discount = input.Discount,
                        TaxableAmount = item.LineTotal,
                        TaxCodeSnapshot = null,
                        TaxRateSnapshot = null,
                        TaxAmount = 0m,
                        LineTotal = item.LineTotal
                    };
                    db.ServiceOrderItems.Add(row);
                    lineChanges.Add(new { action = "ADDED", catalogItemId = row.CatalogItemId, row.ItemType, row.NameSnapshot, row.Quantity, row.UnitPrice, row.Discount, row.LineTotal });
                }
            }

            var desiredFaultIds = faultIds.ToHashSet();
            foreach (var faultRow in activeFaults.Where(x => !desiredFaultIds.Contains(x.FaultId)))
                faultRow.RemovedAt = now;
            foreach (var fault in faults)
            {
                var row = existingFaults.SingleOrDefault(x => x.FaultId == fault.Id);
                if (row is null)
                    db.ServiceOrderFaults.Add(new ServiceOrderFaultRecord
                    {
                        ServiceOrderId = order.Id,
                        FaultId = fault.Id,
                        DescriptionSnapshot = fault.Description
                    });
                else if (row.RemovedAt is not null)
                {
                    row.RemovedAt = null;
                    row.DescriptionSnapshot = fault.Description;
                }
            }

            if (lineChangesExist)
            {
                if (previousBalanceDue != previousTotal)
                    throw new ServiceOrderEditException("financial_reconciliation_required",
                        "The stored ServiceOrder balance does not match its total. Reconcile the financial ledger before changing Product or Service lines.", 409);
                order.Subtotal = subtotal;
                order.TaxTotal = 0m;
                order.Total = subtotal;
                order.BalanceDue = subtotal;
            }

            await db.SaveChangesAsync(cancellationToken);
            var persistedFaults = db.ServiceOrderFaults.Local
                .Where(x => x.ServiceOrderId == order.Id && x.RemovedAt is null)
                .OrderBy(x => x.Id)
                .Select(x => new { x.Id, x.FaultId, x.DescriptionSnapshot })
                .ToArray();
            var persistedLines = db.ServiceOrderItems.Local
                .Where(x => x.CompanyId == companyId && x.ServiceOrderId == order.Id && x.RemovedAt is null)
                .OrderBy(x => x.Id)
                .Select(x => new
                {
                    x.Id,
                    x.CatalogItemId,
                    x.ItemType,
                    x.NameSnapshot,
                    x.DescriptionSnapshot,
                    x.Quantity,
                    x.UnitPrice,
                    x.Discount,
                    x.LineTotal
                })
                .ToArray();
            var after = new
            {
                device = new
                {
                    id = editedDevice.Id,
                    editedDevice.Brand,
                    editedDevice.Model,
                    editedDevice.SerialNumber
                },
                badSector = order.BadSector,
                total = order.Total,
                balanceDue = order.BalanceDue,
                faults = persistedFaults,
                lines = persistedLines
            };
            var faultsChanged = !activeFaults.Select(x => x.FaultId).Order().SequenceEqual(faultIds.Order());
            var effectiveChange = previousDeviceId != order.DeviceId ||
                                  previousBadSector != order.BadSector ||
                                  faultsChanged ||
                                  lineChanges.Count > 0 ||
                                  previousTotal != order.Total ||
                                  command.Note is { Length: > 0 };
            var description = $"Service order details updated by {actor.EmployeeNameSnapshot}.";
            if (command.Note is { Length: > 0 } note)
                description += $" Note: {note}";

            if (effectiveChange)
            {
                var orderEvent = new ServiceOrderEventRecord
                {
                    CompanyId = companyId,
                    ServiceOrderId = order.Id,
                    ShopId = shopId,
                    EmployeeId = actor.EmployeeId,
                    EventType = "SERVICE_ORDER_EDITED",
                    FromStatus = order.Status,
                    ToStatus = order.Status,
                    Description = description,
                    PayloadJson = JsonSerializer.Serialize(new { before, after, lineChanges }, JsonOptions),
                    OccurredAt = now
                };
                db.ServiceOrderEvents.Add(orderEvent);
                await db.SaveChangesAsync(cancellationToken);
                history.StageAppend(new ServiceOrderHistoryAppendData(
                    companyId, order.Id, shopId, actor.EmployeeId, actor.EmployeeNameSnapshot,
                    "EDIT", description, now,
                    new ServiceOrderHistorySourceReference(ServiceOrderHistorySourceType.ServiceOrderEvent, orderEvent.Id)));
                await db.SaveChangesAsync(cancellationToken);
            }

            var response = new ServiceOrderEditedDto(order.Id.ToString(CultureInfo.InvariantCulture),
                order.DisplayNumber, order.Status, now, actor.EmployeeNameSnapshot, order.Total, order.BalanceDue);
            var responseJson = JsonSerializer.Serialize(response, JsonOptions);
            await CompleteIdempotencyAsync(shopId, order.Id, command.IdempotencyKey, responseJson, 200, now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new ServiceOrderEditResult(200, response);
        }
        catch (ServiceOrderEditException)
        {
            db.ChangeTracker.Clear();
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014" or "40001" or "40P01")
        {
            db.ChangeTracker.Clear();
            throw new RetryableServiceOrderEditException(exception);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    private static bool LineMatches(ServiceOrderItemRecord row, PreparedLine item) =>
        row.CatalogItemId == item.Catalogue.Id &&
        row.ItemType == item.Catalogue.Kind &&
        row.Quantity == item.Input.Quantity &&
        row.UnitPrice == item.Input.UnitPrice &&
        row.Discount == item.Input.Discount &&
        row.LineTotal == item.LineTotal;

    private static string CalculateRequestHash(EditServiceOrderCommand command)
    {
        var payload = JsonSerializer.Serialize(new
        {
            command.ServiceOrderId,
            command.DeviceId,
            command.NewDeviceBrand,
            command.NewDeviceModel,
            command.NewDeviceSerialNumber,
            FaultIds = command.FaultIds!.Order().ToArray(),
            Lines = command.Lines!.Select(x => new
            {
                x.Id,
                x.CatalogItemId,
                x.Quantity,
                x.UnitPrice,
                x.Discount
            }).ToArray(),
            command.BadSector,
            command.Note
        }, JsonOptions);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }

    private async Task<IdempotencyClaim> ClaimIdempotencyAsync(long shopId, long orderId, Guid key,
        string requestHash, CancellationToken cancellationToken)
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
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, orderId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        AddParameter(command, "request_hash", NpgsqlDbType.Char, requestHash);
        AddParameter(command, "created_at", NpgsqlDbType.TimestampTz, timeProvider.GetUtcNow().UtcDateTime);
        if (await command.ExecuteScalarAsync(cancellationToken) is long)
            return new IdempotencyClaim.Claimed();

        var existing = await LoadExistingIdempotencyAsync(shopId, orderId, key, cancellationToken);
        if (existing is null)
            throw new InvalidOperationException("The idempotency claim could not be acquired or loaded.");
        if (existing.ExpiresAt is DateTime expiresAt && expiresAt <= timeProvider.GetUtcNow().UtcDateTime)
        {
            await using var delete = connection.CreateCommand();
            delete.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
            delete.CommandText = "DELETE FROM idempotency_record WHERE id = @id AND expires_at <= @now";
            AddParameter(delete, "id", NpgsqlDbType.Bigint, existing.Id);
            AddParameter(delete, "now", NpgsqlDbType.TimestampTz, timeProvider.GetUtcNow().UtcDateTime);
            await delete.ExecuteNonQueryAsync(cancellationToken);
            return await ClaimIdempotencyAsync(shopId, orderId, key, requestHash, cancellationToken);
        }
        if (!string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal))
            throw new ServiceOrderEditException("idempotency_key_reused",
                "This Idempotency-Key was already used for a different ServiceOrder edit.", 409);
        if (existing.ResponseStatus is not int status || existing.ResponseBody is null)
            throw new ServiceOrderEditException("idempotency_request_in_progress",
                "The edit request is still being processed. Retry with the same Idempotency-Key.", 409);
        return new IdempotencyClaim.Replay(status, existing.ResponseBody);
    }

    private async Task<ExistingIdempotency?> LoadExistingIdempotencyAsync(long shopId, long orderId, Guid key,
        CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
            SELECT id, request_hash, response_status, response_body::text, expires_at
            FROM idempotency_record
            WHERE shop_id = @shop_id AND operation_code = @operation_code
              AND resource_type = @resource_type AND resource_id = @resource_id
              AND idempotency_key = @idempotency_key
            FOR UPDATE
            """;
        AddParameter(command, "shop_id", NpgsqlDbType.Bigint, shopId);
        AddParameter(command, "operation_code", NpgsqlDbType.Varchar, OperationCode);
        AddParameter(command, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, orderId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        return new ExistingIdempotency(reader.GetInt64(0), reader.GetString(1).Trim(),
            reader.IsDBNull(2) ? null : reader.GetInt32(2), reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.IsDBNull(4) ? null : DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc));
    }

    private async Task CompleteIdempotencyAsync(long shopId, long orderId, Guid key, string responseBody,
        int responseStatus, DateTime completedAt, CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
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
        AddParameter(command, "operation_code", NpgsqlDbType.Varchar, OperationCode);
        AddParameter(command, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        AddParameter(command, "resource_id", NpgsqlDbType.Bigint, orderId);
        AddParameter(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new InvalidOperationException("The ServiceOrder edit idempotency claim could not be completed.");
    }

    private static void AddParameter(DbCommand command, string name, NpgsqlDbType type, object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });

    private sealed record PreparedLine(EditServiceOrderLine Input, CatalogItemRecord Catalogue, decimal LineTotal);
    private sealed record ExistingIdempotency(long Id, string RequestHash, int? ResponseStatus, string? ResponseBody, DateTime? ExpiresAt);
    private abstract record IdempotencyClaim
    {
        public sealed record Claimed : IdempotencyClaim;
        public sealed record Replay(int ResponseStatus, string ResponseBody) : IdempotencyClaim;
    }
}
