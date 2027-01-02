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

public sealed class StockTransferReceiptRepository(
    PcHouseStoreDbContext dbContext,
    TimeProvider timeProvider) : IStockTransferReceiptRepository
{
    private const string OperationCode = "STOCK_TRANSFER_RECEIVE";
    private const string ResourceType = "StockTransfer";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<StockTransferReceivedDto> ReceiveAsync(
        ReceiveStockTransferCommand command,
        long companyId,
        long destinationShopId,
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
                    shop.Id == destinationShopId && shop.CompanyId == companyId && shop.IsActive,
                    cancellationToken);
            if (!validSession)
                throw new StockTransferReceiptException(
                    "shop_session_required", "The active destination ShopSession is no longer valid.", 401);

            var requestHash = CalculateRequestHash(command);
            var claim = await ClaimIdempotencyAsync(
                destinationShopId, command.StockTransferId, command.IdempotencyKey, requestHash, cancellationToken);
            if (claim is IdempotencyReplay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return JsonSerializer.Deserialize<StockTransferReceivedDto>(replay.ResponseBody, JsonOptions)
                    ?? throw new InvalidOperationException("The stored StockTransfer receipt response is invalid.");
            }

            long? correctsDiscrepancyId;
            await using (var header = CreateCommand("""
                SELECT status, corrects_discrepancy_id
                FROM stock_transfer
                WHERE id = @transfer_id AND company_id = @company_id AND destination_shop_id = @destination_shop_id
                FOR UPDATE
                """))
            {
                Add(header, "transfer_id", NpgsqlDbType.Bigint, command.StockTransferId);
                Add(header, "company_id", NpgsqlDbType.Bigint, companyId);
                Add(header, "destination_shop_id", NpgsqlDbType.Bigint, destinationShopId);
                await using var headerReader = await header.ExecuteReaderAsync(cancellationToken);
                if (!await headerReader.ReadAsync(cancellationToken))
                    throw new StockTransferReceiptException(
                        "stock_transfer_not_found", "The StockTransfer was not found in the active destination Shop.", 404);
                var status = headerReader.GetString(0);
                correctsDiscrepancyId = headerReader.IsDBNull(1) ? null : headerReader.GetInt64(1);
                await headerReader.DisposeAsync();
                if (status is not ("IN_TRANSIT" or "PARTIALLY_RECEIVED"))
                    throw new StockTransferReceiptException(
                        "stock_transfer_receipt_conflict", "Only an in-transit StockTransfer can be received.", 409);
            }

            var utcNow = timeProvider.GetUtcNow().UtcDateTime;
            var occurredAt = new DateTime(utcNow.Ticks - utcNow.Ticks % 10, DateTimeKind.Utc);
            var serializedResponseLines = await ReceiveSerializedUnitsAsync(command, companyId, destinationShopId, actor, occurredAt, cancellationToken);
            if (serializedResponseLines.Count > 0)
                await RefreshTransferStatusAsync(command.StockTransferId, companyId, destinationShopId, actor, occurredAt, cancellationToken);

            var lines = new List<ReceiptLine>();
            foreach (var selection in (command.Lines ?? []).OrderBy(line => line.StockTransferLineId))
            {
                await using var lineCommand = CreateCommand("""
                    SELECT id, product_catalog_item_id, quantity_dispatched, quantity_received
                    FROM stock_transfer_line
                    WHERE id = @line_id AND transfer_id = @transfer_id AND company_id = @company_id
                    FOR UPDATE
                    """);
                Add(lineCommand, "line_id", NpgsqlDbType.Bigint, selection.StockTransferLineId);
                Add(lineCommand, "transfer_id", NpgsqlDbType.Bigint, command.StockTransferId);
                Add(lineCommand, "company_id", NpgsqlDbType.Bigint, companyId);
                await using var reader = await lineCommand.ExecuteReaderAsync(cancellationToken);
                if (!await reader.ReadAsync(cancellationToken))
                    throw new StockTransferReceiptException(
                        "stock_transfer_line_not_found", "A selected line does not belong to this StockTransfer.", 404);
                var line = new ReceiptLine(
                    reader.GetInt64(0), reader.GetInt64(1), reader.GetInt32(2), reader.GetInt32(3),
                    selection.QuantityReceived);
                await reader.DisposeAsync();
                if (line.QuantityReceived > line.QuantityDispatched - line.QuantityReceivedTotal)
                    throw new StockTransferReceiptException(
                        "stock_transfer_receipt_quantity_exceeded",
                        $"The received quantity exceeds the outstanding quantity for line {line.Id}.",
                        409);
                lines.Add(line);
            }

            var selectedLineIds = lines.Select(line => line.Id).ToHashSet();
            var discrepancyIdsToResolve = command.DiscrepancyIdsToResolve ?? [];
            foreach (var discrepancyId in discrepancyIdsToResolve.Order())
            {
                await using var discrepancyQuery = CreateCommand("""
                    SELECT stock_transfer_line_id, status
                    FROM stock_transfer_discrepancy
                    WHERE id = @discrepancy_id
                      AND transfer_id = @transfer_id
                      AND company_id = @company_id
                    FOR UPDATE
                    """);
                Add(discrepancyQuery, "discrepancy_id", NpgsqlDbType.Bigint, discrepancyId);
                Add(discrepancyQuery, "transfer_id", NpgsqlDbType.Bigint, command.StockTransferId);
                Add(discrepancyQuery, "company_id", NpgsqlDbType.Bigint, companyId);
                await using var discrepancyReader = await discrepancyQuery.ExecuteReaderAsync(cancellationToken);
                if (!await discrepancyReader.ReadAsync(cancellationToken))
                    throw new StockTransferReceiptException(
                        "stock_transfer_discrepancy_not_found",
                        $"Discrepancy {discrepancyId} does not belong to this StockTransfer.",
                        404);
                var discrepancyLineId = discrepancyReader.IsDBNull(0) ? (long?)null : discrepancyReader.GetInt64(0);
                var discrepancyStatus = discrepancyReader.GetString(1);
                await discrepancyReader.DisposeAsync();
                if (discrepancyStatus != "OPEN")
                    throw new StockTransferReceiptException(
                        "stock_transfer_discrepancy_conflict",
                        $"Discrepancy {discrepancyId} is no longer open.",
                        409);
                if (discrepancyLineId is not long selectedLineId || !selectedLineIds.Contains(selectedLineId))
                    throw new StockTransferReceiptException(
                        "stock_transfer_discrepancy_line_mismatch",
                        $"Discrepancy {discrepancyId} must reference a line included in this receipt.",
                        409);
            }

            foreach (var line in lines)
            {
                await using (var ensureInventory = CreateCommand("""
                    INSERT INTO shop_inventory (
                        company_id, shop_id, product_catalog_item_id,
                        is_quantity_tracked_product, quantity_on_hand, quantity_reserved)
                    VALUES (@company_id, @shop_id, @product_id, TRUE, 0, 0)
                    ON CONFLICT (shop_id, product_catalog_item_id) DO NOTHING
                    """))
                {
                    Add(ensureInventory, "company_id", NpgsqlDbType.Bigint, companyId);
                    Add(ensureInventory, "shop_id", NpgsqlDbType.Bigint, destinationShopId);
                    Add(ensureInventory, "product_id", NpgsqlDbType.Bigint, line.ProductCatalogItemId);
                    await ensureInventory.ExecuteNonQueryAsync(cancellationToken);
                }

                long inventoryId;
                await using (var inventoryQuery = CreateCommand("""
                    SELECT id FROM shop_inventory
                    WHERE company_id = @company_id AND shop_id = @shop_id
                      AND product_catalog_item_id = @product_id
                    FOR UPDATE
                    """))
                {
                    Add(inventoryQuery, "company_id", NpgsqlDbType.Bigint, companyId);
                    Add(inventoryQuery, "shop_id", NpgsqlDbType.Bigint, destinationShopId);
                    Add(inventoryQuery, "product_id", NpgsqlDbType.Bigint, line.ProductCatalogItemId);
                    inventoryId = Convert.ToInt64(await inventoryQuery.ExecuteScalarAsync(cancellationToken));
                }

                await using var movement = CreateCommand("""
                    INSERT INTO inventory_movement
                        (company_id, shop_id, product_catalog_item_id, shop_inventory_id,
                         quantity_delta, movement_kind, employee_id, occurred_at, reason, stock_transfer_line_id)
                    VALUES
                        (@company_id, @shop_id, @product_id, @inventory_id,
                         @quantity_delta, 'TRANSFER_IN', @employee_id, @occurred_at,
                         'Inter-shop stock transfer receipt', @transfer_line_id)
                    """);
                Add(movement, "company_id", NpgsqlDbType.Bigint, companyId);
                Add(movement, "shop_id", NpgsqlDbType.Bigint, destinationShopId);
                Add(movement, "product_id", NpgsqlDbType.Bigint, line.ProductCatalogItemId);
                Add(movement, "inventory_id", NpgsqlDbType.Bigint, inventoryId);
                Add(movement, "quantity_delta", NpgsqlDbType.Integer, line.QuantityReceived);
                Add(movement, "employee_id", NpgsqlDbType.Bigint, actor.EmployeeId);
                Add(movement, "occurred_at", NpgsqlDbType.TimestampTz, occurredAt);
                Add(movement, "transfer_line_id", NpgsqlDbType.Bigint, line.Id);
                await movement.ExecuteNonQueryAsync(cancellationToken);
            }

            var responseLines = new List<StockTransferReceivedLineDto>();
            foreach (var line in lines)
            {
                await using var query = CreateCommand("""
                    SELECT quantity_received, quantity_dispatched - quantity_received
                    FROM stock_transfer_line
                    WHERE id = @line_id AND company_id = @company_id
                    """);
                Add(query, "line_id", NpgsqlDbType.Bigint, line.Id);
                Add(query, "company_id", NpgsqlDbType.Bigint, companyId);
                await using var reader = await query.ExecuteReaderAsync(cancellationToken);
                if (!await reader.ReadAsync(cancellationToken))
                    throw new InvalidOperationException("A received StockTransfer line disappeared.");
                responseLines.Add(new StockTransferReceivedLineDto(
                    line.Id, line.ProductCatalogItemId, line.QuantityReceived,
                    reader.GetInt32(0), reader.GetInt32(1)));
            }

            string finalStatus;
            await using (var statusQuery = CreateCommand(
                "SELECT status FROM stock_transfer WHERE id = @transfer_id AND company_id = @company_id"))
            {
                Add(statusQuery, "transfer_id", NpgsqlDbType.Bigint, command.StockTransferId);
                Add(statusQuery, "company_id", NpgsqlDbType.Bigint, companyId);
                finalStatus = Convert.ToString(await statusQuery.ExecuteScalarAsync(cancellationToken))!;
            }

            foreach (var discrepancyId in discrepancyIdsToResolve.Order())
            {
                await using var resolve = CreateCommand("""
                    UPDATE stock_transfer_discrepancy
                    SET status = 'RESOLVED_BY_RECEIPT',
                        resolved_at = @resolved_at,
                        resolved_by_employee_id = @employee_id,
                        resolution_reason = 'Resolved by subsequent physical receipt explicitly associated by the receiving employee'
                    WHERE id = @discrepancy_id
                      AND transfer_id = @transfer_id
                      AND company_id = @company_id
                      AND status = 'OPEN'
                    """);
                Add(resolve, "resolved_at", NpgsqlDbType.TimestampTz, occurredAt);
                Add(resolve, "employee_id", NpgsqlDbType.Bigint, actor.EmployeeId);
                Add(resolve, "discrepancy_id", NpgsqlDbType.Bigint, discrepancyId);
                Add(resolve, "transfer_id", NpgsqlDbType.Bigint, command.StockTransferId);
                Add(resolve, "company_id", NpgsqlDbType.Bigint, companyId);
                if (await resolve.ExecuteNonQueryAsync(cancellationToken) != 1)
                    throw new StockTransferReceiptException(
                        "stock_transfer_discrepancy_conflict",
                        $"Discrepancy {discrepancyId} changed while the receipt was being processed.",
                        409);
            }

            long? resolvedCorrectiveDiscrepancyId = null;
            if (correctsDiscrepancyId is long correctiveDiscrepancyId && finalStatus == "RECEIVED")
            {
                await using var resolveCorrective = CreateCommand("""
                    UPDATE stock_transfer_discrepancy
                    SET status = 'RESOLVED_BY_CORRECTIVE_TRANSFER',
                        resolved_at = @resolved_at,
                        resolved_by_employee_id = @employee_id,
                        resolution_reason = 'Resolved by full physical receipt of the linked corrective transfer',
                        resolution_transfer_id = @corrective_transfer_id
                    WHERE id = @discrepancy_id
                      AND company_id = @company_id
                      AND status = 'OPEN'
                    """);
                Add(resolveCorrective, "resolved_at", NpgsqlDbType.TimestampTz, occurredAt);
                Add(resolveCorrective, "employee_id", NpgsqlDbType.Bigint, actor.EmployeeId);
                Add(resolveCorrective, "corrective_transfer_id", NpgsqlDbType.Bigint, command.StockTransferId);
                Add(resolveCorrective, "discrepancy_id", NpgsqlDbType.Bigint, correctiveDiscrepancyId);
                Add(resolveCorrective, "company_id", NpgsqlDbType.Bigint, companyId);
                if (await resolveCorrective.ExecuteNonQueryAsync(cancellationToken) == 1)
                    resolvedCorrectiveDiscrepancyId = correctiveDiscrepancyId;
            }

            var response = new StockTransferReceivedDto(
                command.StockTransferId, finalStatus, occurredAt, actor.EmployeeId,
                actor.EmployeeNameSnapshot, responseLines, discrepancyIdsToResolve.Order().ToArray(),
                resolvedCorrectiveDiscrepancyId, serializedResponseLines);
            await CompleteIdempotencyAsync(
                destinationShopId, command.StockTransferId, command.IdempotencyKey,
                JsonSerializer.Serialize(response, JsonOptions), occurredAt, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }
        catch (StockTransferReceiptException)
        {
            dbContext.ChangeTracker.Clear();
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014")
        {
            dbContext.ChangeTracker.Clear();
            throw new StockTransferReceiptException(
                "stock_transfer_receipt_conflict",
                "The StockTransfer is being changed by another request. Retry with the same Idempotency-Key.",
                409, exception);
        }
        catch (PostgresException exception) when (
            exception.SqlState is "23503" or "23505" or "23514" or "22003")
        {
            dbContext.ChangeTracker.Clear();
            throw new StockTransferReceiptException(
                "stock_transfer_receipt_conflict",
                "The StockTransfer could not be received because its state or quantity changed.",
                409, exception);
        }
        catch
        {
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<IReadOnlyList<StockTransferReceivedSerializedLineDto>> ReceiveSerializedUnitsAsync(
        ReceiveStockTransferCommand command, long companyId, long destinationShopId,
        ValidatedEmployee actor, DateTime occurredAt, CancellationToken cancellationToken)
    {
        var selections = command.SerializedLines ?? [];
        if (selections.Count == 0) return [];
        var lineIds = selections.Select(line => line.StockTransferUnitLineId).Order().ToArray();
        if (lineIds.Distinct().Count() != lineIds.Length)
            throw new StockTransferReceiptException(
                "duplicate_serialized_transfer_line",
                "A serialized transfer line may be received only once per request.",
                400);
        await using (var unitLocks = CreateCommand("""
            SELECT u.id FROM stock_transfer_unit_line l
            JOIN refurbished_unit u ON u.id = l.refurbished_unit_id AND u.company_id = l.company_id
            WHERE l.id = ANY(@line_ids) AND l.transfer_id = @transfer_id AND l.company_id = @company_id
            ORDER BY u.id FOR UPDATE OF u
            """))
        {
            Add(unitLocks, "line_ids", NpgsqlDbType.Array | NpgsqlDbType.Bigint, lineIds);
            Add(unitLocks, "transfer_id", NpgsqlDbType.Bigint, command.StockTransferId);
            Add(unitLocks, "company_id", NpgsqlDbType.Bigint, companyId);
            var locked = new List<long>();
            await using var reader = await unitLocks.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) locked.Add(reader.GetInt64(0));
            if (locked.Count != lineIds.Length)
                throw new StockTransferReceiptException("stock_transfer_unit_line_not_found", "A selected serialized line does not belong to this StockTransfer.", 404);
        }

        var byId = selections.ToDictionary(line => line.StockTransferUnitLineId);
        var received = new List<StockTransferReceivedSerializedLineDto>(selections.Count);
        await using var lineLocks = CreateCommand("""
            SELECT l.id, l.refurbished_unit_id, u.asset_code, u.status, u.current_shop_id,
                   EXISTS (SELECT 1 FROM stock_transfer_unit_discrepancy d WHERE d.stock_transfer_unit_line_id = l.id
                     AND d.transfer_id = l.transfer_id AND d.company_id = l.company_id AND d.status = 'OPEN'
                     AND d.discrepancy_type = 'IDENTITY_MISMATCH'),
                   EXISTS (SELECT 1 FROM stock_transfer_unit_discrepancy d WHERE d.stock_transfer_unit_line_id = l.id
                     AND d.transfer_id = l.transfer_id AND d.company_id = l.company_id AND d.status = 'OPEN'
                     AND d.discrepancy_type IN ('CONDITION', 'DAMAGED'))
            FROM stock_transfer_unit_line l
            JOIN refurbished_unit u ON u.id = l.refurbished_unit_id AND u.company_id = l.company_id
            WHERE l.id = ANY(@line_ids) AND l.transfer_id = @transfer_id
              AND l.company_id = @company_id AND l.destination_shop_id = @destination_shop_id
            ORDER BY u.id FOR UPDATE OF l
            """);
        Add(lineLocks, "line_ids", NpgsqlDbType.Array | NpgsqlDbType.Bigint, lineIds);
        Add(lineLocks, "transfer_id", NpgsqlDbType.Bigint, command.StockTransferId);
        Add(lineLocks, "company_id", NpgsqlDbType.Bigint, companyId);
        Add(lineLocks, "destination_shop_id", NpgsqlDbType.Bigint, destinationShopId);
        await using (var reader = await lineLocks.ExecuteReaderAsync(cancellationToken))
        {
            var rows = new List<(long LineId, long UnitId, string AssetCode, string Status, long? ShopId, bool IdentityMismatch, bool ConditionIssue)>();
            while (await reader.ReadAsync(cancellationToken))
                rows.Add((reader.GetInt64(0), reader.GetInt64(1), reader.GetString(2), reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetInt64(4), reader.GetBoolean(5), reader.GetBoolean(6)));
            await reader.DisposeAsync();
            if (rows.Count != lineIds.Length)
                throw new StockTransferReceiptException("stock_transfer_unit_line_not_found", "A selected serialized line does not belong to this destination Shop.", 404);
            foreach (var row in rows)
            {
                var selection = byId[row.LineId];
                if (row.Status != "IN_TRANSIT" || row.ShopId is not null)
                    throw new StockTransferReceiptException("stock_transfer_unit_state_conflict", $"Serialized unit line {row.LineId} is not in transit.", 409);
                if (row.IdentityMismatch || !string.Equals(row.AssetCode.Trim(), selection.ObservedAssetCode!.Trim(), StringComparison.OrdinalIgnoreCase))
                    throw new StockTransferReceiptException("stock_transfer_unit_identity_mismatch", $"The observed asset identity does not match serialized unit line {row.LineId}.", 409);
                var condition = row.ConditionIssue ? "QUARANTINED" : selection.ReceivedCondition!.Trim().ToUpperInvariant();
                await using (var unit = CreateCommand("""
                    UPDATE refurbished_unit SET current_shop_id = @destination_shop_id, status = @unit_status,
                        updated_at = @occurred_at, version = version + 1
                    WHERE id = @unit_id AND company_id = @company_id AND status = 'IN_TRANSIT' AND current_shop_id IS NULL
                    """))
                {
                    Add(unit, "destination_shop_id", NpgsqlDbType.Bigint, destinationShopId);
                    Add(unit, "unit_status", NpgsqlDbType.Varchar, condition);
                    Add(unit, "occurred_at", NpgsqlDbType.TimestampTz, occurredAt);
                    Add(unit, "unit_id", NpgsqlDbType.Bigint, row.UnitId);
                    Add(unit, "company_id", NpgsqlDbType.Bigint, companyId);
                    if (await unit.ExecuteNonQueryAsync(cancellationToken) != 1)
                        throw new StockTransferReceiptException("stock_transfer_unit_state_conflict", "Serialized unit changed while being received.", 409);
                }
                await using (var line = CreateCommand("""
                    UPDATE stock_transfer_unit_line SET status = 'RECEIVED', received_condition = @condition,
                        received_by_employee_id = @employee_id, received_at = @received_at
                    WHERE id = @line_id AND transfer_id = @transfer_id AND company_id = @company_id AND status = 'DISPATCHED'
                    """))
                {
                    Add(line, "condition", NpgsqlDbType.Varchar, condition);
                    Add(line, "employee_id", NpgsqlDbType.Bigint, actor.EmployeeId);
                    Add(line, "received_at", NpgsqlDbType.TimestampTz, occurredAt);
                    Add(line, "line_id", NpgsqlDbType.Bigint, row.LineId);
                    Add(line, "transfer_id", NpgsqlDbType.Bigint, command.StockTransferId);
                    Add(line, "company_id", NpgsqlDbType.Bigint, companyId);
                    if (await line.ExecuteNonQueryAsync(cancellationToken) != 1)
                        throw new StockTransferReceiptException("stock_transfer_unit_state_conflict", "Serialized transfer line changed while being received.", 409);
                }
                received.Add(new StockTransferReceivedSerializedLineDto(row.LineId, row.UnitId, row.AssetCode, condition));
            }
        }
        return received;
    }

    private async Task RefreshTransferStatusAsync(
        long transferId, long companyId, long destinationShopId, ValidatedEmployee actor,
        DateTime occurredAt, CancellationToken cancellationToken)
    {
        await using var enable = CreateCommand("SELECT set_config('app.stock_transfer_transition', 'on', TRUE)");
        await enable.ExecuteNonQueryAsync(cancellationToken);
        await using var update = CreateCommand("""
            WITH state AS (
                SELECT
                    EXISTS (SELECT 1 FROM stock_transfer_line WHERE transfer_id = @transfer_id AND company_id = @company_id
                            AND quantity_received < quantity_dispatched) AS quantity_outstanding,
                    EXISTS (SELECT 1 FROM stock_transfer_unit_line WHERE transfer_id = @transfer_id AND company_id = @company_id
                            AND status = 'DISPATCHED') AS serialized_outstanding,
                    EXISTS (SELECT 1 FROM stock_transfer_unit_line WHERE transfer_id = @transfer_id AND company_id = @company_id
                            AND status = 'CANCELLED') AS has_cancellations,
                    (EXISTS (SELECT 1 FROM stock_transfer_line WHERE transfer_id = @transfer_id AND company_id = @company_id
                             AND quantity_received > 0)
                     OR EXISTS (SELECT 1 FROM stock_transfer_unit_line WHERE transfer_id = @transfer_id AND company_id = @company_id
                                AND status = 'RECEIVED')) AS has_receipts
            )
            UPDATE stock_transfer SET status = CASE
                WHEN NOT quantity_outstanding AND NOT serialized_outstanding AND has_cancellations THEN 'CLOSED_WITH_CANCELLATIONS'
                WHEN NOT quantity_outstanding AND NOT serialized_outstanding THEN 'RECEIVED'
                WHEN has_receipts THEN 'PARTIALLY_RECEIVED' ELSE 'IN_TRANSIT' END,
                received_by_employee_id = @employee_id, received_at = @received_at, version = version + 1
            FROM state WHERE id = @transfer_id AND company_id = @company_id AND destination_shop_id = @destination_shop_id
            """);
        Add(update, "transfer_id", NpgsqlDbType.Bigint, transferId);
        Add(update, "company_id", NpgsqlDbType.Bigint, companyId);
        Add(update, "destination_shop_id", NpgsqlDbType.Bigint, destinationShopId);
        Add(update, "employee_id", NpgsqlDbType.Bigint, actor.EmployeeId);
        Add(update, "received_at", NpgsqlDbType.TimestampTz, occurredAt);
        if (await update.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new StockTransferReceiptException("stock_transfer_receipt_conflict", "The StockTransfer could not be updated after serialized receipt.", 409);
    }

    private async Task<IdempotencyClaim> ClaimIdempotencyAsync(
        long shopId, long transferId, Guid key, string requestHash, CancellationToken cancellationToken)
    {
        await using (var scopeLock = CreateCommand("SELECT pg_advisory_xact_lock(hashtextextended(@lock_key, 0))"))
        {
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
                var expiresAt = reader.IsDBNull(5) ? (DateTime?)null : DateTime.SpecifyKind(reader.GetDateTime(5), DateTimeKind.Utc);
                await reader.DisposeAsync();
                var now = timeProvider.GetUtcNow().UtcDateTime;
                if (expiresAt is DateTime expiry && expiry <= now)
                {
                    await using var delete = CreateCommand("DELETE FROM idempotency_record WHERE id = @id AND expires_at <= @now");
                    Add(delete, "id", NpgsqlDbType.Bigint, id);
                    Add(delete, "now", NpgsqlDbType.TimestampTz, now);
                    await delete.ExecuteNonQueryAsync(cancellationToken);
                }
                else
                {
                    if (resourceType != ResourceType || resourceId != transferId || existingHash != requestHash)
                        throw new StockTransferReceiptException(
                            "idempotency_key_reused", "This Idempotency-Key was already used for a different StockTransfer receipt.", 409);
                    if (responseBody is null)
                        throw new StockTransferReceiptException(
                            "idempotency_request_in_progress", "The StockTransfer receipt is still being processed. Retry with the same Idempotency-Key.", 409);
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
        long shopId, long transferId, Guid key, string responseBody, DateTime completedAt,
        CancellationToken cancellationToken)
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
            throw new InvalidOperationException("The StockTransfer receipt idempotency claim could not be completed.");
    }

    private DbCommand CreateCommand(string commandText)
    {
        var command = dbContext.Database.GetDbConnection().CreateCommand();
        command.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = commandText;
        return command;
    }

    private static string CalculateRequestHash(ReceiveStockTransferCommand command)
    {
        var normalizedLines = (command.Lines ?? []).OrderBy(line => line.StockTransferLineId)
            .Select(line => new { stockTransferLineId = line.StockTransferLineId, quantityReceived = line.QuantityReceived });
        var normalizedSerializedLines = (command.SerializedLines ?? []).OrderBy(line => line.StockTransferUnitLineId)
            .Select(line => new { stockTransferUnitLineId = line.StockTransferUnitLineId, observedAssetCode = line.ObservedAssetCode?.Trim(), receivedCondition = line.ReceivedCondition?.Trim().ToUpperInvariant() });
        var normalizedDiscrepancyIds = (command.DiscrepancyIdsToResolve ?? []).Order();
        var payload = JsonSerializer.Serialize(new
        {
            stockTransferId = command.StockTransferId,
            lines = normalizedLines,
            serializedLines = normalizedSerializedLines,
            discrepancyIdsToResolve = normalizedDiscrepancyIds
        }, JsonOptions);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }

    private static void Add(DbCommand command, string name, NpgsqlDbType type, object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });

    private sealed record ReceiptLine(long Id, long ProductCatalogItemId, int QuantityDispatched, int QuantityReceivedTotal, int QuantityReceived);
    private abstract record IdempotencyClaim;
    private sealed record IdempotencyClaimed : IdempotencyClaim;
    private sealed record IdempotencyReplay(string ResponseBody) : IdempotencyClaim;
}
