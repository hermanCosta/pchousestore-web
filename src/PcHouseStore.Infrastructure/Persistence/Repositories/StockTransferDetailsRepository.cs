using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;
using PcHouseStore.Application.Stock.Transfers;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class StockTransferDetailsRepository(PcHouseStoreDbContext dbContext)
    : IStockTransferDetailsRepository
{
    public async Task<StockTransferDetailsDto?> GetAsync(
        long companyId,
        long shopId,
        long stockTransferId,
        CancellationToken cancellationToken = default)
    {
        if (companyId <= 0) throw new ArgumentOutOfRangeException(nameof(companyId));
        if (shopId <= 0) throw new ArgumentOutOfRangeException(nameof(shopId));
        if (stockTransferId <= 0) throw new ArgumentOutOfRangeException(nameof(stockTransferId));

        var activeScope = await dbContext.Shops.AsNoTracking().AnyAsync(
            shop => shop.Id == shopId && shop.CompanyId == companyId && shop.IsActive,
            cancellationToken);
        var activeCompany = await dbContext.Companies.AsNoTracking().AnyAsync(
            company => company.Id == companyId && company.IsActive,
            cancellationToken);
        if (!activeScope || !activeCompany)
            throw new UnauthorizedAccessException("The active ShopSession is no longer valid.");

        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead, cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY;", cancellationToken);
        var connection = dbContext.Database.GetDbConnection();

        StockTransferDetailsDto? header;
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction.GetDbTransaction();
            command.CommandText = """
                SELECT transfer.id,
                       transfer.status,
                       transfer.created_at,
                       transfer.source_shop_id,
                       source_shop.name,
                       transfer.destination_shop_id,
                       destination_shop.name,
                       transfer.created_by_employee_id,
                       transfer.dispatched_by_employee_id,
                       transfer.dispatched_at,
                       transfer.received_by_employee_id,
                       transfer.received_at,
                       transfer.cancelled_by_employee_id,
                       transfer.cancelled_at,
                       transfer.version
                FROM stock_transfer transfer
                JOIN shop source_shop
                  ON source_shop.id = transfer.source_shop_id
                 AND source_shop.company_id = transfer.company_id
                JOIN shop destination_shop
                  ON destination_shop.id = transfer.destination_shop_id
                 AND destination_shop.company_id = transfer.company_id
                WHERE transfer.id = @transferId
                  AND transfer.company_id = @companyId
                  AND (transfer.source_shop_id = @shopId OR transfer.destination_shop_id = @shopId)
                """;
            Add(command, "transferId", NpgsqlDbType.Bigint, stockTransferId);
            Add(command, "companyId", NpgsqlDbType.Bigint, companyId);
            Add(command, "shopId", NpgsqlDbType.Bigint, shopId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                header = null;
            }
            else
            {
                header = new StockTransferDetailsDto(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetDateTime(2),
                reader.GetInt64(3),
                reader.GetString(4),
                reader.GetInt64(5),
                reader.GetString(6),
                reader.GetInt64(7),
                reader.IsDBNull(8) ? null : reader.GetInt64(8),
                reader.IsDBNull(9) ? null : reader.GetDateTime(9),
                reader.IsDBNull(10) ? null : reader.GetInt64(10),
                reader.IsDBNull(11) ? null : reader.GetDateTime(11),
                reader.IsDBNull(12) ? null : reader.GetInt64(12),
                reader.IsDBNull(13) ? null : reader.GetDateTime(13),
                reader.GetInt64(14),
                []);
            }
        }

        if (header is null)
        {
            await transaction.CommitAsync(cancellationToken);
            return null;
        }

        var lines = new List<StockTransferDetailsLineDto>();
        var movementsByLine = new Dictionary<long, List<StockTransferMovementDetailsDto>>();
        var lineIds = new List<long>();

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction.GetDbTransaction();
            command.CommandText = """
                SELECT line.id,
                       line.product_catalog_item_id,
                       item.name,
                       item.sku,
                       line.quantity_requested,
                       line.quantity_dispatched,
                       line.quantity_received
                FROM stock_transfer_line line
                JOIN catalog_item item
                  ON item.id = line.product_catalog_item_id
                 AND item.company_id = line.company_id
                WHERE line.transfer_id = @transferId
                  AND line.company_id = @companyId
                ORDER BY item.name, line.id
                """;
            Add(command, "transferId", NpgsqlDbType.Bigint, stockTransferId);
            Add(command, "companyId", NpgsqlDbType.Bigint, companyId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var id = reader.GetInt64(0);
                lineIds.Add(id);
                movementsByLine[id] = [];
                var requested = reader.GetInt32(4);
                var dispatched = reader.GetInt32(5);
                var received = reader.GetInt32(6);
                lines.Add(new StockTransferDetailsLineDto(
                    id,
                    reader.GetInt64(1),
                    reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3),
                    requested,
                    dispatched,
                    received,
                    dispatched - received,
                    []));
            }
        }

        if (lineIds.Count > 0)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction.GetDbTransaction();
            command.CommandText = """
                SELECT movement.stock_transfer_line_id,
                       movement.id,
                       movement.shop_id,
                       movement.movement_kind,
                       movement.quantity_delta,
                       movement.occurred_at,
                       movement.employee_id
                FROM inventory_movement movement
                WHERE movement.company_id = @companyId
                  AND movement.stock_transfer_line_id = ANY(@lineIds)
                ORDER BY movement.occurred_at, movement.id
                """;
            Add(command, "companyId", NpgsqlDbType.Bigint, companyId);
            Add(command, "lineIds", NpgsqlDbType.Array | NpgsqlDbType.Bigint, lineIds.ToArray());
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var lineId = reader.GetInt64(0);
                if (!movementsByLine.TryGetValue(lineId, out var movements))
                    continue;
                movements.Add(new StockTransferMovementDetailsDto(
                    reader.GetInt64(1),
                    reader.GetInt64(2),
                    reader.GetString(3),
                    reader.GetInt32(4),
                    reader.GetDateTime(5),
                    reader.GetInt64(6)));
            }
        }

        var detailedLines = lines.Select(line => line with
        {
            Movements = movementsByLine[line.Id].ToArray()
        }).ToArray();

        await transaction.CommitAsync(cancellationToken);
        return header with { Lines = detailedLines };
    }

    private static void Add(
        System.Data.Common.DbCommand command,
        string name,
        NpgsqlDbType type,
        object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });
}
