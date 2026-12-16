using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;
using PcHouseStore.Application.ServiceOrders.History;
using PcHouseStore.Infrastructure.Persistence.Entities;
using PcHouseStore.Infrastructure.Persistence.Queries;

namespace PcHouseStore.Infrastructure.Persistence.Repositories;

public sealed class ServiceOrderHistoryRepository(
    PcHouseStoreDbContext dbContext,
    ServiceOrderHistoryCursor cursorProtector) : IServiceOrderHistoryRepository
{
    private const int PageSize = 50;

    async Task<ServiceOrderHistoryReadPage> IServiceOrderHistoryRepository.GetPageAsync(
        long serviceOrderId,
        long companyId,
        long activeShopId,
        ServiceOrderHistoryFilter? filters,
        string? cursor,
        CancellationToken cancellationToken)
    {
        try
        {
            var page = await GetPageAsync(
                serviceOrderId,
                companyId,
                activeShopId,
                filters is null
                    ? null
                    : new ServiceOrderHistoryQueryFilter(
                        filters.EntryTypes,
                        filters.EmployeeId,
                        filters.ShopId,
                        filters.FromDate,
                        filters.ToDate),
                cursor,
                cancellationToken);
            return new ServiceOrderHistoryReadPage(page.Items.Select(ToApplicationEntry).ToArray(), page.NextCursor);
        }
        catch (PcHouseStore.Infrastructure.Persistence.Queries.InvalidServiceOrderHistoryCursorException)
        {
            throw new PcHouseStore.Application.ServiceOrders.History.InvalidServiceOrderHistoryCursorException();
        }
    }

    public Task<bool> IsOrderInActiveShopAsync(
        long serviceOrderId,
        long companyId,
        long shopId,
        CancellationToken cancellationToken = default) =>
        dbContext.ServiceOrders.AsNoTracking().AnyAsync(order =>
            order.Id == serviceOrderId && order.CompanyId == companyId && order.ShopId == shopId,
            cancellationToken);

    public void StageAppend(ServiceOrderHistoryAppendData entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var record = new ServiceOrderHistoryRecord
        {
            CompanyId = entry.CompanyId,
            ServiceOrderId = entry.ServiceOrderId,
            ShopId = entry.ShopId,
            EmployeeId = entry.EmployeeId,
            EmployeeNameSnapshot = entry.EmployeeNameSnapshot,
            EntryType = entry.EntryType,
            Description = entry.Description,
            CreatedAt = DateTime.SpecifyKind(entry.CreatedAtUtc, DateTimeKind.Utc)
        };

        if (entry.Source is { } source)
        {
            switch (source.Type)
            {
                case ServiceOrderHistorySourceType.ServiceOrderEvent:
                    record.ServiceOrderEventId = source.Id;
                    break;
                case ServiceOrderHistorySourceType.PaymentTransaction:
                    record.PaymentTransactionId = source.Id;
                    break;
                case ServiceOrderHistorySourceType.DepositApplication:
                    record.DepositApplicationId = source.Id;
                    break;
                case ServiceOrderHistorySourceType.ServiceOrderTransferEvent:
                    record.ServiceOrderTransferEventId = source.Id;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(entry), "Unsupported History source type.");
            }
        }

        dbContext.ServiceOrderHistory.Add(record);
    }

    private static ServiceOrderHistoryReadEntry ToApplicationEntry(ServiceOrderHistoryEntry entry) => new(
        entry.Id,
        entry.EntryType,
        entry.Description,
        entry.EmployeeName,
        entry.ShopName,
        entry.CreatedAtUtc,
        entry.IsContextOnly,
        entry.Corrections.Select(ToApplicationEntry).ToArray());

    public async Task<ServiceOrderHistoryPage> GetPageAsync(
        long serviceOrderId,
        long companyId,
        long activeShopId,
        ServiceOrderHistoryQueryFilter? filters = null,
        string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        if (serviceOrderId <= 0) throw new ArgumentOutOfRangeException(nameof(serviceOrderId));
        if (companyId <= 0) throw new ArgumentOutOfRangeException(nameof(companyId));
        if (activeShopId <= 0) throw new ArgumentOutOfRangeException(nameof(activeShopId));

        var normalizedFilters = (filters ?? new ServiceOrderHistoryQueryFilter()).Normalize();
        CursorBoundary? boundary = cursor is null
            ? null
            : cursorProtector.Unprotect(cursor, companyId, serviceOrderId, normalizedFilters);

        await using var ownedTransaction = dbContext.Database.CurrentTransaction is null
            ? await dbContext.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken)
            : null;

        var visible = await dbContext.ServiceOrders.AsNoTracking().AnyAsync(order =>
            order.Id == serviceOrderId && order.CompanyId == companyId &&
            (order.ShopId == activeShopId || dbContext.ServiceOrderTransferEvents.Any(transferEvent =>
                transferEvent.ServiceOrderId == serviceOrderId &&
                transferEvent.CompanyId == companyId &&
                transferEvent.EventType == "TRANSFER_RECEIVED")), cancellationToken);
        if (!visible)
            throw new ServiceOrderHistoryNotFoundException();

        var dateWindows = normalizedFilters.FromDate.HasValue || normalizedFilters.ToDate.HasValue
            ? await GetDateWindowsAsync(serviceOrderId, companyId, normalizedFilters, cancellationToken)
            : [];

        var rootParameters = new List<NpgsqlParameter>
        {
            BigintParameter("service_order_id", serviceOrderId),
            BigintParameter("company_id", companyId)
        };
        if (boundary is not null)
        {
            rootParameters.Add(TimestampParameter("cursor_created_at", boundary.CreatedAtUtc));
            rootParameters.Add(BigintParameter("cursor_id", boundary.Id));
        }

        var matchPredicate = BuildMatchPredicate("h", normalizedFilters, dateWindows, rootParameters);
        var roots = await ReadRootPageAsync(
            serviceOrderId,
            companyId,
            boundary,
            matchPredicate,
            rootParameters,
            cancellationToken);

        var hasMore = roots.Count > PageSize;
        if (hasMore) roots.RemoveAt(PageSize);

        IReadOnlyList<ServiceOrderHistoryEntry> items = roots.Count == 0
            ? Array.Empty<ServiceOrderHistoryEntry>()
            : await ReadAndAssembleTreeAsync(
                serviceOrderId,
                companyId,
                normalizedFilters,
                dateWindows,
                roots,
                cancellationToken);

        var nextCursor = hasMore
            ? cursorProtector.Protect(companyId, serviceOrderId, normalizedFilters,
                roots[^1].CreatedAtUtc, roots[^1].Id)
            : null;

        if (ownedTransaction is not null)
            await ownedTransaction.CommitAsync(cancellationToken);

        return new ServiceOrderHistoryPage(items, nextCursor);
    }

    private async Task<List<HistoryDateWindow>> GetDateWindowsAsync(
        long serviceOrderId,
        long companyId,
        NormalizedServiceOrderHistoryQueryFilter filters,
        CancellationToken cancellationToken)
    {
        var responsibleShops = await (
            from history in dbContext.ServiceOrderHistory.AsNoTracking()
            join shop in dbContext.Shops.AsNoTracking()
                on new { history.ShopId, history.CompanyId } equals new { ShopId = shop.Id, shop.CompanyId }
            where history.ServiceOrderId == serviceOrderId &&
                  history.CompanyId == companyId &&
                  (filters.ShopId == null || history.ShopId == filters.ShopId)
            select new { shop.Id, shop.TimeZone })
            .Distinct()
            .ToListAsync(cancellationToken);

        return responsibleShops
            .Select(shop => new HistoryDateWindow(
                shop.Id,
                filters.FromDate.HasValue
                    ? ConvertShopDateToUtc(filters.FromDate.Value, shop.TimeZone)
                    : null,
                filters.ToDate.HasValue && filters.ToDate.Value != DateOnly.MaxValue
                    ? ConvertShopDateToUtc(filters.ToDate.Value.AddDays(1), shop.TimeZone)
                    : null))
            .ToList();
    }

    private async Task<List<HistoryRoot>> ReadRootPageAsync(
        long serviceOrderId,
        long companyId,
        CursorBoundary? boundary,
        string matchPredicate,
        IReadOnlyCollection<NpgsqlParameter> parameters,
        CancellationToken cancellationToken)
    {
        var cursorPredicate = boundary is null
            ? string.Empty
            : "AND (candidate.created_at, candidate.id) < (@cursor_created_at, @cursor_id)";
        var sql = $"""
            WITH RECURSIVE matching AS (
                SELECT h.id, h.corrects_history_entry_id
                FROM service_order_history AS h
                WHERE h.service_order_id = @service_order_id
                  AND h.company_id = @company_id
                  {matchPredicate}
            ), ancestors AS (
                SELECT id, corrects_history_entry_id FROM matching
                UNION
                SELECT parent.id, parent.corrects_history_entry_id
                FROM service_order_history AS parent
                INNER JOIN ancestors AS child
                    ON child.corrects_history_entry_id = parent.id
                WHERE parent.service_order_id = @service_order_id
                  AND parent.company_id = @company_id
            )
            SELECT candidate.id, candidate.created_at
            FROM ancestors AS root
            INNER JOIN service_order_history AS candidate ON candidate.id = root.id
            WHERE candidate.corrects_history_entry_id IS NULL
              {cursorPredicate}
            ORDER BY candidate.created_at DESC, candidate.id DESC
            LIMIT {PageSize + 1}
            """;

        return await ReadAsync(sql, parameters, reader => new HistoryRoot(
            reader.GetInt64(0),
            DateTime.SpecifyKind(reader.GetDateTime(1), DateTimeKind.Utc)), cancellationToken);
    }

    private async Task<IReadOnlyList<ServiceOrderHistoryEntry>> ReadAndAssembleTreeAsync(
        long serviceOrderId,
        long companyId,
        NormalizedServiceOrderHistoryQueryFilter filters,
        IReadOnlyList<HistoryDateWindow> dateWindows,
        IReadOnlyList<HistoryRoot> roots,
        CancellationToken cancellationToken)
    {
        var parameters = new List<NpgsqlParameter>
        {
            BigintParameter("service_order_id", serviceOrderId),
            BigintParameter("company_id", companyId),
            new("root_ids", NpgsqlDbType.Array | NpgsqlDbType.Bigint) { Value = roots.Select(root => root.Id).ToArray() }
        };
        var matchPredicate = BuildMatchPredicate("h", filters, dateWindows, parameters);
        var sql = $"""
            WITH RECURSIVE matching AS (
                SELECT h.id
                FROM service_order_history AS h
                WHERE h.service_order_id = @service_order_id
                  AND h.company_id = @company_id
                  {matchPredicate}
            ), history_tree AS (
                SELECT h.id, h.service_order_id, h.company_id, h.shop_id,
                       h.employee_name_snapshot, h.entry_type, h.description,
                       h.corrects_history_entry_id, h.created_at, shop.name AS shop_name
                FROM service_order_history AS h
                INNER JOIN shop ON shop.id = h.shop_id AND shop.company_id = h.company_id
                WHERE h.id = ANY(@root_ids)
                  AND h.service_order_id = @service_order_id
                  AND h.company_id = @company_id
                UNION ALL
                SELECT child.id, child.service_order_id, child.company_id, child.shop_id,
                       child.employee_name_snapshot, child.entry_type, child.description,
                       child.corrects_history_entry_id, child.created_at, shop.name AS shop_name
                FROM service_order_history AS child
                INNER JOIN history_tree AS parent
                    ON child.corrects_history_entry_id = parent.id
                INNER JOIN shop ON shop.id = child.shop_id AND shop.company_id = child.company_id
                WHERE child.service_order_id = @service_order_id
                  AND child.company_id = @company_id
            )
            SELECT tree.id, tree.employee_name_snapshot, tree.entry_type, tree.description,
                   tree.shop_name, tree.created_at, tree.corrects_history_entry_id,
                   (matching.id IS NOT NULL) AS matches_filters
            FROM history_tree AS tree
            LEFT JOIN matching ON matching.id = tree.id
            ORDER BY tree.created_at ASC, tree.id ASC
            """;

        var rows = await ReadAsync(sql, parameters, reader => new HistoryTreeRow(
            reader.GetInt64(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            DateTime.SpecifyKind(reader.GetDateTime(5), DateTimeKind.Utc),
            reader.IsDBNull(6) ? null : reader.GetInt64(6),
            reader.GetBoolean(7)), cancellationToken);

        var nodes = rows.ToDictionary(row => row.Id, row => new HistoryNode(row, filters.HasFilters && !row.MatchesFilters));
        foreach (var node in nodes.Values)
        {
            if (node.Row.CorrectsHistoryEntryId is long parentId && nodes.TryGetValue(parentId, out var parent))
                parent.Corrections.Add(node);
        }

        return roots
            .Select(root => nodes[root.Id])
            .Select(ToEntry)
            .ToArray();
    }

    private static string BuildMatchPredicate(
        string alias,
        NormalizedServiceOrderHistoryQueryFilter filters,
        IReadOnlyCollection<HistoryDateWindow> dateWindows,
        ICollection<NpgsqlParameter> parameters)
    {
        var clauses = new List<string>();
        if (filters.EntryTypes.Length > 0)
        {
            parameters.Add(new NpgsqlParameter("entry_types", NpgsqlDbType.Array | NpgsqlDbType.Text)
            {
                Value = filters.EntryTypes
            });
            clauses.Add($"{alias}.entry_type = ANY(@entry_types)");
        }

        if (filters.EmployeeId is long employeeId)
        {
            parameters.Add(BigintParameter("employee_id", employeeId));
            clauses.Add($"{alias}.employee_id = @employee_id");
        }

        if (filters.ShopId is long shopId)
        {
            parameters.Add(BigintParameter("shop_id", shopId));
            clauses.Add($"{alias}.shop_id = @shop_id");
        }

        if (filters.FromDate.HasValue || filters.ToDate.HasValue)
        {
            if (dateWindows.Count == 0)
            {
                clauses.Add("FALSE");
            }
            else
            {
                var shopClauses = new List<string>();
                var index = 0;
                foreach (var window in dateWindows)
                {
                    var terms = new List<string> { $"{alias}.shop_id = @date_shop_{index}" };
                    parameters.Add(BigintParameter($"date_shop_{index}", window.ShopId));
                    if (window.FromUtc is DateTime fromUtc)
                    {
                        terms.Add($"{alias}.created_at >= @date_from_{index}");
                        parameters.Add(TimestampParameter($"date_from_{index}", fromUtc));
                    }

                    if (window.ToUtcExclusive is DateTime toUtc)
                    {
                        terms.Add($"{alias}.created_at < @date_to_{index}");
                        parameters.Add(TimestampParameter($"date_to_{index}", toUtc));
                    }

                    shopClauses.Add($"({string.Join(" AND ", terms)})");
                    index++;
                }

                clauses.Add($"({string.Join(" OR ", shopClauses)})");
            }
        }

        return clauses.Count == 0 ? string.Empty : $"AND {string.Join(" AND ", clauses)}";
    }

    private static DateTime ConvertShopDateToUtc(DateOnly date, string timeZoneId)
    {
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        var localMidnight = DateTime.SpecifyKind(date.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(localMidnight, timeZone);
    }

    private async Task<List<T>> ReadAsync<T>(
        string sql,
        IEnumerable<NpgsqlParameter> parameters,
        Func<DbDataReader, T> project,
        CancellationToken cancellationToken)
    {
        var connection = dbContext.Database.GetDbConnection();
        var shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose) await dbContext.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            if (dbContext.Database.CurrentTransaction is not null)
                command.Transaction = dbContext.Database.CurrentTransaction.GetDbTransaction();
            foreach (var parameter in parameters) command.Parameters.Add(parameter);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var results = new List<T>();
            while (await reader.ReadAsync(cancellationToken)) results.Add(project(reader));
            return results;
        }
        finally
        {
            if (shouldClose) await dbContext.Database.CloseConnectionAsync();
        }
    }

    private static ServiceOrderHistoryEntry ToEntry(HistoryNode node) => new(
        node.Row.Id,
        node.Row.EntryType,
        node.Row.Description,
        node.Row.EmployeeName,
        node.Row.ShopName,
        node.Row.CreatedAtUtc,
        node.IsContextOnly,
        node.Corrections.Select(ToEntry).ToArray());

    private static NpgsqlParameter BigintParameter(string name, long value) =>
        new(name, NpgsqlDbType.Bigint) { Value = value };

    private static NpgsqlParameter TimestampParameter(string name, DateTime value) =>
        new(name, NpgsqlDbType.TimestampTz) { Value = DateTime.SpecifyKind(value, DateTimeKind.Utc) };

    private sealed record HistoryRoot(long Id, DateTime CreatedAtUtc);
    private sealed record HistoryDateWindow(long ShopId, DateTime? FromUtc, DateTime? ToUtcExclusive);
    private sealed record HistoryTreeRow(
        long Id,
        string EmployeeName,
        string EntryType,
        string Description,
        string ShopName,
        DateTime CreatedAtUtc,
        long? CorrectsHistoryEntryId,
        bool MatchesFilters);

    private sealed class HistoryNode(HistoryTreeRow row, bool isContextOnly)
    {
        public HistoryTreeRow Row { get; } = row;
        public bool IsContextOnly { get; } = isContextOnly;
        public List<HistoryNode> Corrections { get; } = [];
    }
}
