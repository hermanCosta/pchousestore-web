using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PcHouseStore.Api;
using PcHouseStore.Application.Sales.Creation;

namespace PcHouseStore.IntegrationTests;

public sealed class SaleHttpContractTests
{
    [Fact]
    public async Task CreateEndpoint_ParsesRequestAndReturns201WithoutExposingCredentials()
    {
        var resource = new SaleCreatedDto(
            "1001", "OPEN", "EUR", DateTime.UtcNow, "20", "Customer Name", 100m,
            [new("40", "50", "PRODUCT", "Laptop", 2, 50m, 100m)]);
        var handler = new StubSaleCreationHandler(new SaleCreationResult(201, resource));
        var context = new DefaultHttpContext();
        using var services = new ServiceCollection().AddLogging().AddOptions<JsonOptions>().Services.BuildServiceProvider();
        context.RequestServices = services;
        await using var body = new MemoryStream();
        context.Response.Body = body;
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var request = new CreateSaleHttpRequest("20",
            [new CreateSaleLineHttpRequest("50", 2)], "EMP001", "secret");
        var key = Guid.NewGuid();
        var create = typeof(SaleEndpoints).GetMethod("CreateAsync", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(create);

        var pending = Assert.IsAssignableFrom<Task<IResult>>(create!.Invoke(null,
            [request, key.ToString(), handler, context, loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(201, context.Response.StatusCode);
        Assert.Equal(key, handler.Command!.IdempotencyKey);
        Assert.Equal(20, handler.Command.CustomerId);
        Assert.Equal(50, handler.Command.Lines![0].CatalogItemId);
        Assert.Equal(2, handler.Command.Lines[0].Quantity);
        Assert.Equal("EMP001", handler.Command.EmployeeCredentials!.EmployeeCode);
        Assert.Equal("secret", handler.Command.EmployeeCredentials.Password);
        body.Position = 0;
        using var json = await JsonDocument.ParseAsync(body);
        Assert.Equal("1001", json.RootElement.GetProperty("id").GetString());
        Assert.Equal("OPEN", json.RootElement.GetProperty("status").GetString());
        Assert.Equal("EUR", json.RootElement.GetProperty("currencyCode").GetString());
        Assert.DoesNotContain("secret", json.RootElement.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateEndpoint_MapsBusinessErrorsAndRejectsInvalidIdempotencyKey()
    {
        var handler = new StubSaleCreationHandler(exception: new SaleCreationException(
            "customer_not_found", "Customer was not found in this Company.", 404));
        var context = new DefaultHttpContext();
        using var services = new ServiceCollection().AddLogging().AddOptions<JsonOptions>().Services.BuildServiceProvider();
        context.RequestServices = services;
        await using var body = new MemoryStream();
        context.Response.Body = body;
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var request = new CreateSaleHttpRequest("20",
            [new CreateSaleLineHttpRequest("50", 1)], "EMP001", "secret");
        var create = typeof(SaleEndpoints).GetMethod("CreateAsync", BindingFlags.Static | BindingFlags.NonPublic)!;

        var invalidKey = Assert.IsAssignableFrom<Task<IResult>>(create.Invoke(null,
            [request, "not-a-guid", handler, context, loggerFactory, CancellationToken.None]));
        await (await invalidKey).ExecuteAsync(context);
        Assert.Equal(400, context.Response.StatusCode);
        Assert.Null(handler.Command);

        context.Response.Clear();
        body.SetLength(0);
        var validKey = Assert.IsAssignableFrom<Task<IResult>>(create.Invoke(null,
            [request, Guid.NewGuid().ToString(), handler, context, loggerFactory, CancellationToken.None]));
        await (await validKey).ExecuteAsync(context);
        Assert.Equal(404, context.Response.StatusCode);
        body.Position = 0;
        using var json = await JsonDocument.ParseAsync(body);
        Assert.Equal("customer_not_found", json.RootElement.GetProperty("code").GetString());
        Assert.DoesNotContain("secret", json.RootElement.ToString(), StringComparison.Ordinal);
    }

    private sealed class StubSaleCreationHandler(
        SaleCreationResult? result = null,
        SaleCreationException? exception = null) : ISaleCreationCommandHandler
    {
        public CreateSaleCommand? Command { get; private set; }

        public Task<SaleCreationResult> HandleAsync(
            CreateSaleCommand command,
            CancellationToken cancellationToken = default)
        {
            Command = command;
            if (exception is not null) throw exception;
            return Task.FromResult(result!);
        }
    }
}
