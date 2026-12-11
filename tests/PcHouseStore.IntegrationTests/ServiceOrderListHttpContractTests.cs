using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PcHouseStore.Api;
using PcHouseStore.Application.ServiceOrders.Listing;

namespace PcHouseStore.IntegrationTests;

public sealed class ServiceOrderListHttpContractTests
{
    [Fact]
    public async Task ListEndpoint_ParsesFiltersAndUsesDocumentedDefaults()
    {
        var handler = new StubListHandler();
        var context = CreateContext("?search=%20John%20&status=created,in_progress&createdFrom=2026-12-01T00:00:00%2B01:00&createdTo=2026-12-10T00:00:00Z&page=2&pageSize=25&sortBy=displayNumber&sortDirection=asc");

        await ExecuteListAsync(context, handler);

        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal(" John ", handler.Query!.Search);
        Assert.Equal(["created", "in_progress"], handler.Query.Statuses);
        Assert.Equal(DateTimeOffset.Parse("2026-12-01T00:00:00+01:00"), handler.Query.CreatedFrom);
        Assert.Equal(DateTimeOffset.Parse("2026-12-10T00:00:00Z"), handler.Query.CreatedTo);
        Assert.Equal(2, handler.Query.Page);
        Assert.Equal(25, handler.Query.PageSize);
        Assert.Equal("displayNumber", handler.Query.SortBy);
        Assert.Equal("asc", handler.Query.SortDirection);
        context.Response.Body.Position = 0;
        using var json = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal(0, json.RootElement.GetProperty("totalItems").GetInt64());
    }

    [Fact]
    public async Task ListEndpoint_RejectsDateWithoutExplicitOffset()
    {
        var handler = new StubListHandler();
        var context = CreateContext("?createdFrom=2026-12-01T00:00:00");

        await ExecuteListAsync(context, handler);

        Assert.Equal(400, context.Response.StatusCode);
        Assert.Null(handler.Query);
    }

    [Fact]
    public async Task ListEndpoint_AppliesDefaultPaginationAndOrdering()
    {
        var handler = new StubListHandler();
        var context = CreateContext("");

        await ExecuteListAsync(context, handler);

        Assert.Equal(1, handler.Query!.Page);
        Assert.Equal(20, handler.Query.PageSize);
        Assert.Equal("createdAt", handler.Query.SortBy);
        Assert.Equal("desc", handler.Query.SortDirection);
    }

    private static DefaultHttpContext CreateContext(string query)
    {
        var context = new DefaultHttpContext();
        context.Request.QueryString = new QueryString(query);
        var services = new ServiceCollection().AddOptions<JsonOptions>().Services.BuildServiceProvider();
        context.RequestServices = services;
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static async Task ExecuteListAsync(DefaultHttpContext context, StubListHandler handler)
    {
        var method = typeof(ServiceOrderEndpoints).GetMethod("ListAsync", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(method);
        var pending = Assert.IsAssignableFrom<Task<IResult>>(method!.Invoke(null,
            [context, handler, LoggerFactory.Create(_ => { }), CancellationToken.None]));
        await (await pending).ExecuteAsync(context);
    }

    private sealed class StubListHandler : IServiceOrderListQueryHandler
    {
        public ServiceOrderListQuery? Query { get; private set; }

        public Task<ServiceOrderListResponseDto> HandleAsync(
            ServiceOrderListQuery query,
            CancellationToken cancellationToken = default)
        {
            Query = query;
            return Task.FromResult(new ServiceOrderListResponseDto([], query.Page, query.PageSize, 0, 0));
        }
    }
}
