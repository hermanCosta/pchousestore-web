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

public sealed class StockTransferCreationRepository(
    PcHouseStoreDbContext dbContext,
    TimeProvider timeProvider) : IStockTransferCreationRepository
{
    private const string OperationCode = "STOCK_TRANSFER_CREATE";
    private const string ResourceType = "Shop";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<StockTransferCreatedDto> CreateAsync(
        CreateStockTransferCommand command,
        long companyId,
        long sourceShopId,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default)
    {
        var orderedLines = (command.Lines ?? Array.Empty<StockTransferLineSelection>())
            .OrderBy(line => line.ProductCatalogItemId).ToArray();
        var orderedSerializedUnits = (command.SerializedUnits ?? Array.Empty<StockTransferSerializedUnitSelection>())
            .OrderBy(unit => unit.RefurbishedUnitId).ToArray();
        var requestHash = CalculateRequestHash(
            command.DestinationShopId, orderedLines, orderedSerializedUnits, command.CorrectsDiscrepancyId);

        try
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted, cancellationToken);
            await dbContext.Database.ExecuteSqlRawAsync(
                "SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '15s';", cancellationToken);

            var company = await dbContext.Companies.AsNoTracking()
                .SingleOrDefaultAsync(record => record.Id == companyId && record.IsActive, cancellationToken);
            var sourceShop = await dbContext.Shops.AsNoTracking()
                .SingleOrDefaultAsync(shop =>
                    shop.Id == sourceShopId && shop.CompanyId == companyId && shop.IsActive,
                    cancellationToken);
            if (company is null || sourceShop is null)
                throw new StockTransferCreationException(
                    "shop_session_required", "The active ShopSession is no longer valid.", 401);

            var claim = await ClaimIdempotencyAsync(
                sourceShopId, command.IdempotencyKey, requestHash, cancellationToken);
            if (claim is IdempotencyReplay replay)
            {
                await transaction.CommitAsync(cancellationToken);
                return JsonSerializer.Deserialize<StockTransferCreatedDto>(replay.ResponseBody, JsonOptions)
                    ?? throw new InvalidOperationException("The stored StockTransfer response is invalid.");
            }

            var destinationShop = await dbContext.Shops.AsNoTracking()
                .SingleOrDefaultAsync(shop =>
                    shop.Id == command.DestinationShopId && shop.CompanyId == companyId && shop.IsActive,
                    cancellationToken);
            if (destinationShop is null)
                throw new StockTransferCreationException(
                    "destination_shop_not_found",
                    "The destination Shop was not found or is not active in this Company.",
                    404);

            if (destinationShop.Id == sourceShopId)
                throw new StockTransferCreationException(
                    "stock_transfer_same_shop",
                    "The source and destination Shops must be different.",
                    400);

            var productIds = orderedLines.Select(line => line.ProductCatalogItemId).ToArray();
            var products = await dbContext.CatalogItems.AsNoTracking()
                .Where(item => item.CompanyId == companyId && productIds.Contains(item.Id))
                .Select(item => new
                {
                    item.Id,
                    item.Kind,
                    item.InventoryTrackingMode,
                    item.IsActive
                })
                .ToListAsync(cancellationToken);

            if (products.Count != productIds.Length)
                throw new StockTransferCreationException(
                    "stock_transfer_product_not_found",
                    "One or more selected Products were not found in this Company.",
                    404);

            if (products.Any(product => !product.IsActive))
                throw new StockTransferCreationException(
                    "stock_transfer_product_inactive",
                    "All selected Products must be active.",
                    409);

            if (products.Any(product =>
                    product.Kind != "PRODUCT" || product.InventoryTrackingMode != "QUANTITY"))
                throw new StockTransferCreationException(
                    "stock_transfer_product_not_quantity_tracked",
                    "StockTransfers support quantity-tracked Products only.",
                    409);

            if (orderedSerializedUnits.Length > 0)
                await ValidateSerializedUnitsAsync(
                    orderedSerializedUnits, companyId, sourceShopId, cancellationToken);

            if (command.CorrectsDiscrepancyId is long discrepancyId)
            {
                await ValidateCorrectiveDiscrepancyAsync(
                    discrepancyId, companyId, sourceShopId, destinationShop.Id,
                    orderedLines[0], cancellationToken);
            }

            var now = timeProvider.GetUtcNow().UtcDateTime;
            var transferId = await InsertTransferAsync(
                companyId, sourceShopId, destinationShop.Id, actor.EmployeeId,
                command.CorrectsDiscrepancyId, now, cancellationToken);

            var createdLines = new List<StockTransferCreatedLineDto>(orderedLines.Length);
            foreach (var line in orderedLines)
            {
                var lineId = await InsertTransferLineAsync(
                    transferId, companyId, sourceShopId, destinationShop.Id,
                    line.ProductCatalogItemId, line.Quantity, cancellationToken);
                createdLines.Add(new StockTransferCreatedLineDto(
                    lineId, line.ProductCatalogItemId, line.Quantity));
            }

            var createdSerializedUnits = new List<StockTransferCreatedSerializedUnitDto>(orderedSerializedUnits.Length);
            foreach (var unit in orderedSerializedUnits)
            {
                var unitLineId = await InsertTransferUnitLineAsync(
                    transferId, companyId, sourceShopId, destinationShop.Id,
                    unit.RefurbishedUnitId, cancellationToken);
                createdSerializedUnits.Add(new StockTransferCreatedSerializedUnitDto(
                    unitLineId, unit.RefurbishedUnitId));
            }

            var response = new StockTransferCreatedDto(
                transferId,
                sourceShopId,
                destinationShop.Id,
                "DRAFT",
                now,
                actor.EmployeeId,
                actor.EmployeeNameSnapshot,
                createdLines,
                command.CorrectsDiscrepancyId,
                createdSerializedUnits);

            await CompleteIdempotencyAsync(
                sourceShopId,
                command.IdempotencyKey,
                JsonSerializer.Serialize(response, JsonOptions),
                now,
                cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            return response;
        }
        catch (StockTransferCreationException)
        {
            dbContext.ChangeTracker.Clear();
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState is "55P03" or "57014")
        {
            dbContext.ChangeTracker.Clear();
            throw new StockTransferCreationException(
                "stock_transfer_conflict",
                "The transfer or inventory is being changed by another request. Retry with the same Idempotency-Key.",
                409,
                exception);
        }
        catch (PostgresException exception) when (exception.SqlState is "23503" or "23505" or "23514" or "22003")
        {
            dbContext.ChangeTracker.Clear();
            throw new StockTransferCreationException(
                "stock_transfer_persistence_conflict",
                "The selected Shop or Product is no longer eligible for this StockTransfer.",
                409,
                exception);
        }
        catch
        {
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<long> InsertTransferAsync(
        long companyId,
        long sourceShopId,
        long destinationShopId,
        long employeeId,
        long? correctsDiscrepancyId,
        DateTime createdAt,
        CancellationToken cancellationToken)
    {
        await using var command = CreateCommand("""
            INSERT INTO stock_transfer
                (company_id, source_shop_id, destination_shop_id, status, created_by_employee_id, created_at, corrects_discrepancy_id)
            VALUES
                (@company_id, @source_shop_id, @destination_shop_id, 'DRAFT', @employee_id, @created_at, @corrects_discrepancy_id)
            RETURNING id
            """);
        Add(command, "company_id", NpgsqlDbType.Bigint, companyId);
        Add(command, "source_shop_id", NpgsqlDbType.Bigint, sourceShopId);
        Add(command, "destination_shop_id", NpgsqlDbType.Bigint, destinationShopId);
        Add(command, "employee_id", NpgsqlDbType.Bigint, employeeId);
        Add(command, "created_at", NpgsqlDbType.TimestampTz, createdAt);
        Add(command, "corrects_discrepancy_id", NpgsqlDbType.Bigint, (object?)correctsDiscrepancyId ?? DBNull.Value);
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken));
    }

    private async Task ValidateCorrectiveDiscrepancyAsync(
        long discrepancyId, long companyId, long sourceShopId, long destinationShopId,
        StockTransferLineSelection line, CancellationToken cancellationToken)
    {
        await using var command = CreateCommand("""
            SELECT d.discrepancy_type, d.expected_quantity, d.observed_quantity,
                   t.source_shop_id, t.destination_shop_id, d.status,
                   l.product_catalog_item_id
            FROM stock_transfer_discrepancy d
            JOIN stock_transfer t ON t.id = d.transfer_id AND t.company_id = d.company_id
            JOIN stock_transfer_line l ON l.id = d.stock_transfer_line_id
                 AND l.transfer_id = d.transfer_id AND l.company_id = d.company_id
            WHERE d.id = @discrepancy_id AND d.company_id = @company_id
            FOR UPDATE OF d, t
            """);
        Add(command, "discrepancy_id", NpgsqlDbType.Bigint, discrepancyId);
        Add(command, "company_id", NpgsqlDbType.Bigint, companyId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new StockTransferCreationException(
                "stock_transfer_discrepancy_not_found",
                "The corrective discrepancy was not found or does not reference a transfer line.",
                404);
        var type = reader.GetString(0);
        var expected = reader.GetInt32(1);
        var observed = reader.GetInt32(2);
        var originalSourceShopId = reader.GetInt64(3);
        var originalDestinationShopId = reader.GetInt64(4);
        var status = reader.GetString(5);
        var productId = reader.GetInt64(6);
        await reader.DisposeAsync();
        if (status != "OPEN")
            throw new StockTransferCreationException(
                "stock_transfer_discrepancy_conflict", "Only an OPEN discrepancy can have a corrective transfer.", 409);
        if (type is not ("SHORT" or "DAMAGED"))
            throw new StockTransferCreationException(
                "stock_transfer_discrepancy_not_correctable",
                "Only SHORT or DAMAGED discrepancies can be corrected by a replacement transfer.", 409);
        var correctionQuantity = type == "SHORT" ? expected - observed : observed;
        if (sourceShopId != originalSourceShopId || destinationShopId != originalDestinationShopId)
            throw new StockTransferCreationException(
                "stock_transfer_corrective_scope_mismatch",
                "A corrective transfer must use the original transfer's source and destination Shops.", 409);
        if (line.ProductCatalogItemId != productId || line.Quantity != correctionQuantity)
            throw new StockTransferCreationException(
                "stock_transfer_corrective_line_mismatch",
                "A corrective transfer must contain the same Product and exact correction quantity recorded by the discrepancy.",
                409);
    }

    private async Task ValidateSerializedUnitsAsync(
        IReadOnlyList<StockTransferSerializedUnitSelection> units,
        long companyId,
        long sourceShopId,
        CancellationToken cancellationToken)
    {
        var unitIds = units.Select(unit => unit.RefurbishedUnitId).ToArray();
        await using var command = CreateCommand("""
            SELECT u.id, u.status, u.current_shop_id, c.is_active,
                   u.is_serialized_unit_product
            FROM refurbished_unit u
            JOIN catalog_item c
              ON c.id = u.product_catalog_item_id
             AND c.company_id = u.company_id
            WHERE u.company_id = @company_id
              AND u.id = ANY(@unit_ids)
            ORDER BY u.id
            FOR UPDATE OF u
            """);
        Add(command, "company_id", NpgsqlDbType.Bigint, companyId);
        Add(command, "unit_ids", NpgsqlDbType.Array | NpgsqlDbType.Bigint, unitIds);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var found = 0;
        while (await reader.ReadAsync(cancellationToken))
        {
            found++;
            var status = reader.GetString(1);
            var currentShopId = reader.IsDBNull(2) ? (long?)null : reader.GetInt64(2);
            var catalogActive = reader.GetBoolean(3);
            var serializedProduct = reader.GetBoolean(4);
            if (!catalogActive || !serializedProduct)
                throw new StockTransferCreationException(
                    "stock_transfer_serialized_unit_not_eligible",
                    "Every selected unit must belong to an active serialized Product.",
                    409);
            if (status != "AVAILABLE" || currentShopId != sourceShopId)
                throw new StockTransferCreationException(
                    "stock_transfer_serialized_unit_unavailable",
                    "Every selected unit must be AVAILABLE at the source Shop.",
                    409);
        }

        if (found != unitIds.Length)
            throw new StockTransferCreationException(
                "stock_transfer_serialized_unit_not_found",
                "One or more serialized units were not found in this Company.",
                404);
    }

    private async Task<long> InsertTransferUnitLineAsync(
        long transferId,
        long companyId,
        long sourceShopId,
        long destinationShopId,
        long refurbishedUnitId,
        CancellationToken cancellationToken)
    {
        await using var command = CreateCommand("""
            INSERT INTO stock_transfer_unit_line
                (transfer_id, company_id, source_shop_id, destination_shop_id, refurbished_unit_id, status)
            VALUES
                (@transfer_id, @company_id, @source_shop_id, @destination_shop_id, @unit_id, 'DRAFT')
            RETURNING id
            """);
        Add(command, "transfer_id", NpgsqlDbType.Bigint, transferId);
        Add(command, "company_id", NpgsqlDbType.Bigint, companyId);
        Add(command, "source_shop_id", NpgsqlDbType.Bigint, sourceShopId);
        Add(command, "destination_shop_id", NpgsqlDbType.Bigint, destinationShopId);
        Add(command, "unit_id", NpgsqlDbType.Bigint, refurbishedUnitId);
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken));
    }

    private async Task<long> InsertTransferLineAsync(
        long transferId,
        long companyId,
        long sourceShopId,
        long destinationShopId,
        long productId,
        int quantity,
        CancellationToken cancellationToken)
    {
        await using var command = CreateCommand("""
            INSERT INTO stock_transfer_line
                (transfer_id, company_id, source_shop_id, destination_shop_id,
                 product_catalog_item_id, is_quantity_tracked_product, quantity_requested)
            VALUES
                (@transfer_id, @company_id, @source_shop_id, @destination_shop_id,
                 @product_id, TRUE, @quantity)
            RETURNING id
            """);
        Add(command, "transfer_id", NpgsqlDbType.Bigint, transferId);
        Add(command, "company_id", NpgsqlDbType.Bigint, companyId);
        Add(command, "source_shop_id", NpgsqlDbType.Bigint, sourceShopId);
        Add(command, "destination_shop_id", NpgsqlDbType.Bigint, destinationShopId);
        Add(command, "product_id", NpgsqlDbType.Bigint, productId);
        Add(command, "quantity", NpgsqlDbType.Integer, quantity);
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken));
    }

    private async Task<IdempotencyClaim> ClaimIdempotencyAsync(
        long shopId,
        Guid key,
        string requestHash,
        CancellationToken cancellationToken)
    {
        var connection = dbContext.Database.GetDbConnection();
        await using var command = CreateCommand("""
            INSERT INTO idempotency_record
                (shop_id, operation_code, resource_type, resource_id, idempotency_key, request_hash, created_at)
            VALUES
                (@shop_id, @operation_code, @resource_type, @resource_id, @idempotency_key, @request_hash, @created_at)
            ON CONFLICT (shop_id, operation_code, resource_type, resource_id, idempotency_key) DO NOTHING
            RETURNING id
            """);
        Add(command, "shop_id", NpgsqlDbType.Bigint, shopId);
        Add(command, "operation_code", NpgsqlDbType.Varchar, OperationCode);
        Add(command, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        Add(command, "resource_id", NpgsqlDbType.Bigint, shopId);
        Add(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        Add(command, "request_hash", NpgsqlDbType.Char, requestHash);
        Add(command, "created_at", NpgsqlDbType.TimestampTz, timeProvider.GetUtcNow().UtcDateTime);
        if (await command.ExecuteScalarAsync(cancellationToken) is long)
            return new IdempotencyClaimed();

        await using var query = connection.CreateCommand();
        query.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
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
        Add(query, "resource_type", NpgsqlDbType.Varchar, ResourceType);
        Add(query, "resource_id", NpgsqlDbType.Bigint, shopId);
        Add(query, "idempotency_key", NpgsqlDbType.Uuid, key);

        await using var reader = await query.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException("The StockTransfer idempotency claim could not be loaded.");

        var id = reader.GetInt64(0);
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
            delete.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
            delete.CommandText = "DELETE FROM idempotency_record WHERE id = @id AND expires_at <= @now";
            Add(delete, "id", NpgsqlDbType.Bigint, id);
            Add(delete, "now", NpgsqlDbType.TimestampTz, now);
            await delete.ExecuteNonQueryAsync(cancellationToken);
            return await ClaimIdempotencyAsync(shopId, key, requestHash, cancellationToken);
        }

        if (!string.Equals(existingHash, requestHash, StringComparison.Ordinal))
            throw new StockTransferCreationException(
                "idempotency_key_reused",
                "This Idempotency-Key was already used for a different StockTransfer request.",
                409);

        if (responseStatus is null || responseBody is null)
            throw new StockTransferCreationException(
                "idempotency_request_in_progress",
                "The StockTransfer request is still being processed. Retry with the same Idempotency-Key.",
                409);

        return new IdempotencyReplay(responseBody);
    }

    private async Task CompleteIdempotencyAsync(
        long shopId,
        Guid key,
        string responseBody,
        DateTime completedAt,
        CancellationToken cancellationToken)
    {
        await using var command = CreateCommand("""
            UPDATE idempotency_record
            SET response_status = 201, response_body = @response_body,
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
        Add(command, "resource_id", NpgsqlDbType.Bigint, shopId);
        Add(command, "idempotency_key", NpgsqlDbType.Uuid, key);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new InvalidOperationException("The StockTransfer idempotency claim could not be completed.");
    }

    private DbCommand CreateCommand(string commandText)
    {
        var command = dbContext.Database.GetDbConnection().CreateCommand();
        command.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = commandText;
        return command;
    }

    private static string CalculateRequestHash(
        long destinationShopId,
        IReadOnlyList<StockTransferLineSelection> lines,
        IReadOnlyList<StockTransferSerializedUnitSelection> serializedUnits,
        long? correctsDiscrepancyId)
    {
        var normalizedLines = lines.Select(line => new
        {
            productCatalogItemId = line.ProductCatalogItemId,
            quantity = line.Quantity
        }).ToArray();
        // Preserve the original hash shape for quantity-only requests so retries
        // created before this extension remain replayable after deployment.
        object normalizedRequest = serializedUnits.Count == 0
            ? new { destinationShopId, correctsDiscrepancyId, lines = normalizedLines }
            : new
            {
                destinationShopId,
                correctsDiscrepancyId,
                lines = normalizedLines,
                serializedUnits = serializedUnits.Select(unit => unit.RefurbishedUnitId).ToArray()
            };
        var payload = JsonSerializer.Serialize(normalizedRequest, JsonOptions);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }

    private static void Add(DbCommand command, string name, NpgsqlDbType type, object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });

    private abstract record IdempotencyClaim;
    private sealed record IdempotencyClaimed : IdempotencyClaim;
    private sealed record IdempotencyReplay(string ResponseBody) : IdempotencyClaim;
}
