using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PcHouseStore.Api;
using PcHouseStore.Application.Stock.Transfers;

namespace PcHouseStore.IntegrationTests;

public sealed class StockTransferHttpContractTests
{
    [Fact]
    public async Task CreateEndpoint_MapsRequestAndReturns201WithoutExposingCredentials()
    {
        var resource = new StockTransferCreatedDto(
            1001, 10, 20, "DRAFT", DateTime.UtcNow, 30, "Employee Name",
            [new StockTransferCreatedLineDto(2001, 3001, 4)]);
        var handler = new StubStockTransferCreationHandler(resource);
        var context = CreateContext(out var body, out var loggerFactory, out var services);
        using var serviceProvider = services;
        var request = new CreateStockTransferHttpRequest(
            20,
            [new CreateStockTransferLineHttpRequest(3001, 4)],
            "EMP001",
            "secret");
        var key = Guid.NewGuid();
        var endpoint = typeof(StockTransferEndpoints).GetMethod("CreateAsync", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(endpoint);

        var pending = Assert.IsAssignableFrom<Task<IResult>>(endpoint!.Invoke(null,
            [request, key.ToString(), handler, context, loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(201, context.Response.StatusCode);
        Assert.Equal(20, handler.Command!.DestinationShopId);
        Assert.Equal(3001, handler.Command.Lines![0].ProductCatalogItemId);
        Assert.Equal(4, handler.Command.Lines[0].Quantity);
        Assert.Equal("EMP001", handler.Command.EmployeeCredentials!.EmployeeCode);
        Assert.Equal("secret", handler.Command.EmployeeCredentials.Password);
        Assert.Equal(key, handler.Command.IdempotencyKey);
        body.Position = 0;
        using var json = await JsonDocument.ParseAsync(body);
        Assert.Equal(1001, json.RootElement.GetProperty("id").GetInt64());
        Assert.Equal("DRAFT", json.RootElement.GetProperty("status").GetString());
        Assert.DoesNotContain("secret", json.RootElement.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateEndpoint_RejectsInvalidIdempotencyKeyBeforeCallingHandler()
    {
        var handler = new StubStockTransferCreationHandler(new StockTransferCreatedDto(
            1001, 10, 20, "DRAFT", DateTime.UtcNow, 30, "Employee Name", []));
        var context = CreateContext(out _, out var loggerFactory, out var services);
        using var serviceProvider = services;
        var request = new CreateStockTransferHttpRequest(
            20, [new CreateStockTransferLineHttpRequest(3001, 4)], "EMP001", "secret");
        var endpoint = typeof(StockTransferEndpoints).GetMethod("CreateAsync", BindingFlags.Static | BindingFlags.NonPublic)!;

        var pending = Assert.IsAssignableFrom<Task<IResult>>(endpoint.Invoke(null,
            [request, "not-a-guid", handler, context, loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(400, context.Response.StatusCode);
        Assert.Null(handler.Command);
    }

    [Fact]
    public async Task CreateEndpoint_MapsApplicationErrorsWithoutExposingCredentials()
    {
        var handler = new StubStockTransferCreationHandler(new StockTransferCreationException(
            "destination_shop_not_found", "Destination Shop was not found.", 404));
        var context = CreateContext(out var body, out var loggerFactory, out var services);
        using var serviceProvider = services;
        var request = new CreateStockTransferHttpRequest(
            20, [new CreateStockTransferLineHttpRequest(3001, 4)], "EMP001", "secret");
        var endpoint = typeof(StockTransferEndpoints).GetMethod("CreateAsync", BindingFlags.Static | BindingFlags.NonPublic)!;

        var pending = Assert.IsAssignableFrom<Task<IResult>>(endpoint.Invoke(null,
            [request, Guid.NewGuid().ToString(), handler, context, loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(404, context.Response.StatusCode);
        body.Position = 0;
        using var json = await JsonDocument.ParseAsync(body);
        Assert.Equal("destination_shop_not_found", json.RootElement.GetProperty("code").GetString());
        Assert.DoesNotContain("secret", json.RootElement.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task DispatchEndpoint_MapsRequestAndReturns200WithoutExposingCredentials()
    {
        var resource = new StockTransferDispatchedDto(
            1001, "IN_TRANSIT", DateTime.UtcNow, 30, "Employee Name",
            [new StockTransferDispatchedLineDto(2001, 3001, 4)]);
        var handler = new StubStockTransferDispatchHandler(resource);
        var context = CreateContext(out var body, out var loggerFactory, out var services);
        using var serviceProvider = services;
        var request = new DispatchStockTransferHttpRequest("EMP001", "secret");
        var key = Guid.NewGuid();
        var endpoint = typeof(StockTransferEndpoints).GetMethod("DispatchAsync", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(endpoint);

        var pending = Assert.IsAssignableFrom<Task<IResult>>(endpoint!.Invoke(null,
            [1001L, request, key.ToString(), handler, context, loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal(1001, handler.Command!.StockTransferId);
        Assert.Equal("EMP001", handler.Command.EmployeeCredentials!.EmployeeCode);
        Assert.Equal("secret", handler.Command.EmployeeCredentials.Password);
        Assert.Equal(key, handler.Command.IdempotencyKey);
        body.Position = 0;
        using var json = await JsonDocument.ParseAsync(body);
        Assert.Equal("IN_TRANSIT", json.RootElement.GetProperty("status").GetString());
        Assert.DoesNotContain("secret", json.RootElement.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task DispatchEndpoint_RejectsInvalidIdempotencyKeyBeforeCallingHandler()
    {
        var handler = new StubStockTransferDispatchHandler(new StockTransferDispatchedDto(
            1001, "IN_TRANSIT", DateTime.UtcNow, 30, "Employee Name", []));
        var context = CreateContext(out _, out var loggerFactory, out var services);
        using var serviceProvider = services;
        var request = new DispatchStockTransferHttpRequest("EMP001", "secret");
        var endpoint = typeof(StockTransferEndpoints).GetMethod("DispatchAsync", BindingFlags.Static | BindingFlags.NonPublic)!;

        var pending = Assert.IsAssignableFrom<Task<IResult>>(endpoint.Invoke(null,
            [1001L, request, "not-a-guid", handler, context, loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(400, context.Response.StatusCode);
        Assert.Null(handler.Command);
    }

    [Fact]
    public async Task DispatchEndpoint_MapsApplicationErrorsWithoutExposingCredentials()
    {
        var handler = new StubStockTransferDispatchHandler(new StockTransferDispatchException(
            "stock_transfer_not_found", "StockTransfer was not found.", 404));
        var context = CreateContext(out var body, out var loggerFactory, out var services);
        using var serviceProvider = services;
        var request = new DispatchStockTransferHttpRequest("EMP001", "secret");
        var endpoint = typeof(StockTransferEndpoints).GetMethod("DispatchAsync", BindingFlags.Static | BindingFlags.NonPublic)!;

        var pending = Assert.IsAssignableFrom<Task<IResult>>(endpoint.Invoke(null,
            [1001L, request, Guid.NewGuid().ToString(), handler, context, loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(404, context.Response.StatusCode);
        body.Position = 0;
        using var json = await JsonDocument.ParseAsync(body);
        Assert.Equal("stock_transfer_not_found", json.RootElement.GetProperty("code").GetString());
        Assert.DoesNotContain("secret", json.RootElement.ToString(), StringComparison.Ordinal);
    }

    private static DefaultHttpContext CreateContext(
        out MemoryStream body,
        out ILoggerFactory loggerFactory,
        out ServiceProvider services)
    {
        var context = new DefaultHttpContext();
        services = new ServiceCollection().AddLogging().AddOptions<JsonOptions>().Services.BuildServiceProvider();
        context.RequestServices = services;
        body = new MemoryStream();
        context.Response.Body = body;
        loggerFactory = LoggerFactory.Create(_ => { });
        return context;
    }

    private sealed class StubStockTransferDispatchHandler : IStockTransferDispatchCommandHandler
    {
        private readonly StockTransferDispatchedDto? result;
        private readonly StockTransferDispatchException? exception;

        public StubStockTransferDispatchHandler(StockTransferDispatchedDto result) => this.result = result;

        public StubStockTransferDispatchHandler(StockTransferDispatchException exception) => this.exception = exception;

        public DispatchStockTransferCommand? Command { get; private set; }

        public Task<StockTransferDispatchedDto> HandleAsync(
            DispatchStockTransferCommand command,
            CancellationToken cancellationToken = default)
        {
            Command = command;
            if (exception is not null)
                throw exception;
            return Task.FromResult(result!);
        }
    }

    private sealed class StubStockTransferCreationHandler : IStockTransferCreationCommandHandler
    {
        private readonly StockTransferCreatedDto? result;
        private readonly StockTransferCreationException? exception;

        public StubStockTransferCreationHandler(StockTransferCreatedDto result) => this.result = result;

        public StubStockTransferCreationHandler(StockTransferCreationException exception) => this.exception = exception;

        public CreateStockTransferCommand? Command { get; private set; }

        public Task<StockTransferCreatedDto> HandleAsync(
            CreateStockTransferCommand command,
            CancellationToken cancellationToken = default)
        {
            Command = command;
            if (exception is not null)
                throw exception;
            return Task.FromResult(result!);
        }
    }
}
