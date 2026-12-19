using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;
using PcHouseStore.Application.Stock.Transfers;
using PcHouseStore.Infrastructure.Persistence;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class StockTransferListRepository(PcHouseStoreDbContext dbContext) : IStockTransferListRepository
{
    public async Task<StockTransferListPageDto> ListAsync(
        StockTransferListQuery query,
        long companyId,
        long shopId,
        CancellationToken cancellationToken = default)
    {
        if (companyId <= 0) throw new ArgumentOutOfRangeException(nameof(companyId));
        if (shopId <= 0) throw new ArgumentOutOfRangeException(nameof(shopId));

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

        const string fromAndWhere = """
            FROM stock_transfer transfer
            JOIN shop source_shop
              ON source_shop.id = transfer.source_shop_id
             AND source_shop.company_id = transfer.company_id
            JOIN shop destination_shop
              ON destination_shop.id = transfer.destination_shop_id
             AND destination_shop.company_id = transfer.company_id
            WHERE transfer.company_id = @companyId
              AND (
                    (@direction = 'ALL' AND
                        (transfer.source_shop_id = @shopId OR transfer.destination_shop_id = @shopId))
                    OR (@direction = 'OUTGOING' AND transfer.source_shop_id = @shopId)
                    OR (@direction = 'INCOMING' AND transfer.destination_shop_id = @shopId)
                  )
              AND (@status IS NULL OR transfer.status = @status)
              AND (@createdFrom IS NULL OR transfer.created_at >= @createdFrom)
              AND (@createdTo IS NULL OR transfer.created_at <= @createdTo)
              AND (
                    @searchPattern IS NULL
                    OR transfer.id::text ILIKE @searchPattern ESCAPE E'\\'
                    OR EXISTS (
                        SELECT 1
                        FROM stock_transfer_line line
                        JOIN catalog_item item
                          ON item.id = line.product_catalog_item_id
                         AND item.company_id = line.company_id
                        WHERE line.transfer_id = transfer.id
                          AND line.company_id = transfer.company_id
                          AND item.name ILIKE @searchPattern ESCAPE E'\\'
                    )
                  )
            """;

        await using var countCommand = dbContext.Database.GetDbConnection().CreateCommand();
        countCommand.Transaction = transaction.GetDbTransaction();
        countCommand.CommandText = $"SELECT COUNT(*) {fromAndWhere}";
        AddParameters(countCommand, query, companyId, shopId);
        var totalCount = Convert.ToInt64(await countCommand.ExecuteScalarAsync(cancellationToken));

        await using var listCommand = dbContext.Database.GetDbConnection().CreateCommand();
        listCommand.Transaction = transaction.GetDbTransaction();
        listCommand.CommandText = $"""
            SELECT transfer.id,
                   transfer.status,
                   transfer.created_at,
                   transfer.source_shop_id,
                   source_shop.name,
                   transfer.destination_shop_id,
                   destination_shop.name,
                   transfer.created_by_employee_id,
                   transfer.dispatched_at,
                   transfer.received_at,
                   (SELECT COUNT(*)::integer FROM stock_transfer_line line
                    WHERE line.transfer_id = transfer.id AND line.company_id = transfer.company_id) AS line_count,
                   (SELECT COALESCE(SUM(line.quantity_requested), 0)::bigint FROM stock_transfer_line line
                    WHERE line.transfer_id = transfer.id AND line.company_id = transfer.company_id) AS quantity_requested,
                   (SELECT COALESCE(SUM(line.quantity_dispatched), 0)::bigint FROM stock_transfer_line line
                    WHERE line.transfer_id = transfer.id AND line.company_id = transfer.company_id) AS quantity_dispatched,
                   (SELECT COALESCE(SUM(line.quantity_received), 0)::bigint FROM stock_transfer_line line
                    WHERE line.transfer_id = transfer.id AND line.company_id = transfer.company_id) AS quantity_received
            {fromAndWhere}
            ORDER BY transfer.created_at DESC, transfer.id DESC
            OFFSET @offset LIMIT @pageSize
            """;
        AddParameters(listCommand, query, companyId, shopId);
        AddParameter(listCommand, "offset", NpgsqlDbType.Integer, checked((query.Page - 1) * query.PageSize));
        AddParameter(listCommand, "pageSize", NpgsqlDbType.Integer, query.PageSize);

        var items = new List<StockTransferListItemDto>();
        await using (var reader = await listCommand.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                items.Add(new StockTransferListItemDto(
                    reader.GetInt64(0),
                    reader.GetString(1),
                    reader.GetDateTime(2),
                    reader.GetInt64(3),
                    reader.GetString(4),
                    reader.GetInt64(5),
                    reader.GetString(6),
                    reader.GetInt64(7),
                    reader.IsDBNull(8) ? null : reader.GetDateTime(8),
                    reader.IsDBNull(9) ? null : reader.GetDateTime(9),
                    reader.GetInt32(10),
                    reader.GetInt64(11),
                    reader.GetInt64(12),
                    reader.GetInt64(13)));
            }
        }

        await transaction.CommitAsync(cancellationToken);
        var totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (double)query.PageSize);
        return new StockTransferListPageDto(items, query.Page, query.PageSize, totalCount, totalPages);
    }

    private static void AddParameters(
        System.Data.Common.DbCommand command,
        StockTransferListQuery query,
        long companyId,
        long shopId)
    {
        AddParameter(command, "companyId", NpgsqlDbType.Bigint, companyId);
        AddParameter(command, "shopId", NpgsqlDbType.Bigint, shopId);
        AddParameter(command, "direction", NpgsqlDbType.Varchar, query.Direction);
        AddParameter(command, "status", NpgsqlDbType.Varchar, (object?)query.Status ?? DBNull.Value);
        AddParameter(command, "createdFrom", NpgsqlDbType.TimestampTz,
            (object?)query.CreatedFrom?.UtcDateTime ?? DBNull.Value);
        AddParameter(command, "createdTo", NpgsqlDbType.TimestampTz,
            (object?)query.CreatedTo?.UtcDateTime ?? DBNull.Value);
        AddParameter(command, "searchPattern", NpgsqlDbType.Text,
            query.Search is null ? DBNull.Value : $"%{EscapeLikePattern(query.Search)}%");
    }

    private static void AddParameter(
        System.Data.Common.DbCommand command,
        string name,
        NpgsqlDbType type,
        object value) =>
        command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });

    private static string EscapeLikePattern(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
}
