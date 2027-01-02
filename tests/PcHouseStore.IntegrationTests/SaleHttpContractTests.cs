using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PcHouseStore.Api;
using PcHouseStore.Application.Sales.Creation;
using PcHouseStore.Application.Sales.Listing;
using PcHouseStore.Application.Finance.PaymentReceipts;
using PcHouseStore.Application.Sales.Delivery;
using PcHouseStore.Application.Sales.Cancellation;
using PcHouseStore.Application.Security;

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
    public async Task CreateEndpoint_PreservesExactRefurbishedUnitReferenceInCommandAndResponse()
    {
        var resource = new SaleCreatedDto(
            "1002", "OPEN", "EUR", DateTime.UtcNow, "20", "Customer Name", 125m,
            [new("41", "50", "PRODUCT", "Refurbished Laptop", 1, 125m, 125m, "7002")]);
        var handler = new StubSaleCreationHandler(new SaleCreationResult(201, resource));
        var context = new DefaultHttpContext();
        using var services = new ServiceCollection().AddLogging().AddOptions<JsonOptions>().Services.BuildServiceProvider();
        context.RequestServices = services;
        await using var body = new MemoryStream();
        context.Response.Body = body;
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var request = new CreateSaleHttpRequest("20",
            [new CreateSaleLineHttpRequest("50", 1, "7002")], "EMP001", "secret");
        var create = typeof(SaleEndpoints).GetMethod("CreateAsync", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(create);

        var pending = Assert.IsAssignableFrom<Task<IResult>>(create!.Invoke(null,
            [request, Guid.NewGuid().ToString(), handler, context, loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(201, context.Response.StatusCode);
        Assert.Equal(7002, Assert.Single(handler.Command!.Lines!).RefurbishedUnitId);
        body.Position = 0;
        using var json = await JsonDocument.ParseAsync(body);
        var line = Assert.Single(json.RootElement.GetProperty("lines").EnumerateArray());
        Assert.Equal("7002", line.GetProperty("refurbishedUnitId").GetString());
        Assert.DoesNotContain("secret", json.RootElement.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateEndpoint_RejectsMalformedRefurbishedUnitIdentifierBeforeCallingHandler()
    {
        var handler = new StubSaleCreationHandler(new SaleCreationResult(
            201,
            new SaleCreatedDto("1003", "OPEN", "EUR", DateTime.UtcNow, "20", "Customer Name", 125m, [])));
        var context = new DefaultHttpContext();
        using var services = new ServiceCollection().AddLogging().AddOptions<JsonOptions>().Services.BuildServiceProvider();
        context.RequestServices = services;
        await using var body = new MemoryStream();
        context.Response.Body = body;
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var request = new CreateSaleHttpRequest("20",
            [new CreateSaleLineHttpRequest("50", 1, "unit-7002")], "EMP001", "secret");
        var create = typeof(SaleEndpoints).GetMethod("CreateAsync", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(create);

        var pending = Assert.IsAssignableFrom<Task<IResult>>(create!.Invoke(null,
            [request, Guid.NewGuid().ToString(), handler, context, loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(400, context.Response.StatusCode);
        Assert.Null(handler.Command);
        body.Position = 0;
        using var json = await JsonDocument.ParseAsync(body);
        Assert.Equal("validation_failed", json.RootElement.GetProperty("code").GetString());
        var error = Assert.Single(json.RootElement.GetProperty("errors").EnumerateArray());
        Assert.Equal("lines[0].refurbishedUnitId", error.GetProperty("field").GetString());
        Assert.Equal("invalid_format", error.GetProperty("code").GetString());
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

    [Fact]
    public async Task ListEndpoint_ParsesShopScopedFiltersAndReturnsPage()
    {
        var page = new SaleListPageDto(
            [new("1001", "OPEN", DateTime.UtcNow, "20", "Customer Name", "+353000000000", 100m, "EUR", 1)],
            2, 10, 11, 2);
        var handler = new StubSaleListHandler(page);
        var context = new DefaultHttpContext();
        context.Request.QueryString = new QueryString(
            "?search=Customer&status=open&createdFrom=2026-12-01T00:00:00Z&createdTo=2026-12-14T23:59:59Z&page=2&pageSize=10&sortDirection=asc");
        using var services = new ServiceCollection().AddLogging().AddOptions<JsonOptions>().Services.BuildServiceProvider();
        context.RequestServices = services;
        await using var body = new MemoryStream();
        context.Response.Body = body;
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var list = typeof(SaleEndpoints).GetMethod("ListAsync", BindingFlags.Static | BindingFlags.NonPublic)!;

        var pending = Assert.IsAssignableFrom<Task<IResult>>(list.Invoke(null,
            [context, handler, loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal("Customer", handler.Query!.Search);
        Assert.Equal(["OPEN"], handler.Query.Statuses);
        Assert.Equal(2, handler.Query.Page);
        Assert.Equal(10, handler.Query.PageSize);
        Assert.Equal("asc", handler.Query.SortDirection);
        body.Position = 0;
        using var json = await JsonDocument.ParseAsync(body);
        Assert.Equal(11, json.RootElement.GetProperty("totalCount").GetInt64());
        Assert.Single(json.RootElement.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task ListEndpoint_RejectsDateWithoutExplicitOffset()
    {
        var handler = new StubSaleListHandler(new([], 1, 20, 0, 0));
        var context = new DefaultHttpContext();
        context.Request.QueryString = new QueryString("?createdFrom=2026-12-01");
        using var services = new ServiceCollection().AddLogging().AddOptions<JsonOptions>().Services.BuildServiceProvider();
        context.RequestServices = services;
        await using var body = new MemoryStream();
        context.Response.Body = body;
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var list = typeof(SaleEndpoints).GetMethod("ListAsync", BindingFlags.Static | BindingFlags.NonPublic)!;

        var pending = Assert.IsAssignableFrom<Task<IResult>>(list.Invoke(null,
            [context, handler, loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(400, context.Response.StatusCode);
        Assert.Null(handler.Query);
    }


    [Fact]
    public async Task DetailsEndpoint_ReturnsSaleItemsAndStockReservationSummary()
    {
        var details = new SaleDetailsDto(
            "1001", "OPEN", DateTime.UtcNow, "20", "Customer Name", "+353000000000",
            "EUR", 100m, 0m, 100m, null, null, null, null, null, null,
            [new("3001", "50", "PRODUCT", "Refurbished Laptop", 1, 100m, 100m, "7002",
                new SaleRefurbishedUnitSnapshotDto(
                    "REF-000702", "Test Brand", "Test Model", "SERIAL-702", "B",
                    "Minor screen scratch",
                    [new SaleRefurbishedUnitAccessorySnapshotDto("Power adapter", "INCLUDED", null)]),
                0, null, false)],
            [new("7001", 30m, DateTime.UtcNow, DateTime.UtcNow,
                [new("7101", "CARD", 30m, 30m, "terminal-approval-1")])], []);
        var handler = new StubSaleDetailsHandler(details);
        var context = new DefaultHttpContext();
        using var services = new ServiceCollection().AddLogging().AddOptions<JsonOptions>().Services.BuildServiceProvider();
        context.RequestServices = services;
        await using var body = new MemoryStream();
        context.Response.Body = body;
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var getDetails = typeof(SaleEndpoints).GetMethod("GetDetailsAsync", BindingFlags.Static | BindingFlags.NonPublic)!;

        var pending = Assert.IsAssignableFrom<Task<IResult>>(getDetails.Invoke(null,
            [1001L, handler, context, loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal(1001L, handler.Query!.SaleId);
        body.Position = 0;
        using var json = await JsonDocument.ParseAsync(body);
        Assert.Equal("1001", json.RootElement.GetProperty("id").GetString());
        var line = Assert.Single(json.RootElement.GetProperty("lines").EnumerateArray());
        Assert.Equal("3001", line.GetProperty("id").GetString());
        Assert.Equal("7002", line.GetProperty("refurbishedUnitId").GetString());
        var unitSnapshot = line.GetProperty("refurbishedUnitSnapshot");
        Assert.Equal("REF-000702", unitSnapshot.GetProperty("assetCode").GetString());
        Assert.Equal("Test Brand", unitSnapshot.GetProperty("brand").GetString());
        Assert.Equal("Test Model", unitSnapshot.GetProperty("model").GetString());
        Assert.Equal("SERIAL-702", unitSnapshot.GetProperty("manufacturerSerial").GetString());
        Assert.Equal("B", unitSnapshot.GetProperty("conditionGradeCode").GetString());
        Assert.Equal("Minor screen scratch", unitSnapshot.GetProperty("knownCosmeticDefects").GetString());
        var accessory = Assert.Single(unitSnapshot.GetProperty("accessories").EnumerateArray());
        Assert.Equal("Power adapter", accessory.GetProperty("name").GetString());
        Assert.Equal("INCLUDED", accessory.GetProperty("status").GetString());
        Assert.Equal(0, line.GetProperty("activeReservedQuantity").GetInt32());
        Assert.Equal(4, line.GetProperty("availableStock").GetInt32());
        Assert.True(line.GetProperty("canReserveStock").GetBoolean());
        var payment = Assert.Single(json.RootElement.GetProperty("payments").EnumerateArray());
        Assert.Equal("7001", payment.GetProperty("id").GetString());
        var allocation = Assert.Single(payment.GetProperty("allocations").EnumerateArray());
        Assert.Equal("7101", allocation.GetProperty("id").GetString());
        Assert.Equal(30m, allocation.GetProperty("refundableAmountRemaining").GetDecimal());
    }

    [Fact]
    public async Task RecordPaymentEndpoint_MapsSaleTargetTenderAllocationsAndIdempotency()
    {
        var handler = new StubPaymentReceiptHandler();
        var context = new DefaultHttpContext();
        using var services = new ServiceCollection().AddLogging().AddOptions<JsonOptions>().Services.BuildServiceProvider();
        context.RequestServices = services;
        await using var body = new MemoryStream();
        context.Response.Body = body;
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var key = Guid.NewGuid();
        var request = new RecordSalePaymentHttpRequest(
            [new RecordSalePaymentAllocationHttpRequest("CASH", 20m, 25m, 5m, null)],
            "EMP001", "secret");
        var endpoint = typeof(SaleEndpoints).GetMethod("RecordPaymentAsync", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(endpoint);

        var pending = Assert.IsAssignableFrom<Task<IResult>>(endpoint!.Invoke(null,
            [1001L, request, key.ToString(), handler, context, loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal(1001L, handler.Command!.SaleId);
        Assert.Equal(key, handler.Command.IdempotencyKey);
        Assert.Equal("CASH", handler.Command.Allocations![0].PaymentMethodCode);
        Assert.Equal(20m, handler.Command.Allocations[0].AmountApplied);
        Assert.Equal(25m, handler.Command.Allocations[0].AmountTendered);
        Assert.Equal(5m, handler.Command.Allocations[0].ChangeAmount);
        Assert.Equal("EMP001", handler.Command.EmployeeCredentials!.EmployeeCode);
        Assert.Equal("secret", handler.Command.EmployeeCredentials.Password);
        body.Position = 0;
        using var json = await JsonDocument.ParseAsync(body);
        Assert.Equal("SALE", json.RootElement.GetProperty("targetType").GetString());
        Assert.Equal("1001", json.RootElement.GetProperty("targetId").GetString());
        Assert.DoesNotContain("secret", json.RootElement.ToString(), StringComparison.Ordinal);
    }

    private sealed class StubSaleListHandler(SaleListPageDto result) : ISaleListQueryHandler
    {
        public SaleListQuery? Query { get; private set; }

        public Task<SaleListPageDto> HandleAsync(SaleListQuery query, CancellationToken cancellationToken = default)
        {
            Query = query;
            return Task.FromResult(result);
        }
    }

    private sealed class StubSaleDetailsHandler(SaleDetailsDto result) : ISaleDetailsQueryHandler
    {
        public SaleDetailsQuery? Query { get; private set; }

        public Task<SaleDetailsDto> HandleAsync(
            SaleDetailsQuery query,
            CancellationToken cancellationToken = default)
        {
            Query = query;
            return Task.FromResult(result);
        }
    }

    [Fact]
    public async Task DeliverEndpoint_MapsEmployeeChallengeAndIdempotency()
    {
        var handler = new StubSaleDeliveryHandler();
        var context = new DefaultHttpContext();
        using var services = new ServiceCollection().AddLogging().AddOptions<JsonOptions>().Services.BuildServiceProvider();
        context.RequestServices = services;
        await using var body = new MemoryStream();
        context.Response.Body = body;
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var key = Guid.NewGuid();
        var request = new RecordSaleDeliveryHttpRequest("EMP001", "secret");
        var endpoint = typeof(SaleEndpoints).GetMethod("DeliverAsync", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(endpoint);

        var pending = Assert.IsAssignableFrom<Task<IResult>>(endpoint!.Invoke(null,
            [1001L, request, key.ToString(), handler, context, loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal(1001L, handler.Command!.SaleId);
        Assert.Equal(key, handler.Command.IdempotencyKey);
        Assert.Equal("EMP001", handler.Command.EmployeeCredentials!.EmployeeCode);
        Assert.Equal("secret", handler.Command.EmployeeCredentials.Password);
        body.Position = 0;
        using var json = await JsonDocument.ParseAsync(body);
        Assert.Equal("DELIVERED", json.RootElement.GetProperty("status").GetString());
        Assert.Equal("1001", json.RootElement.GetProperty("saleId").GetString());
        Assert.DoesNotContain("secret", json.RootElement.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CancelEndpoint_MapsReasonEmployeeChallengeAndIdempotency()
    {
        var handler = new StubSaleCancellationHandler();
        var context = new DefaultHttpContext();
        using var services = new ServiceCollection().AddLogging().AddOptions<JsonOptions>().Services.BuildServiceProvider();
        context.RequestServices = services;
        await using var body = new MemoryStream();
        context.Response.Body = body;
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var key = Guid.NewGuid();
        var request = new CancelSaleHttpRequest("Customer changed mind", "EMP001", "secret");
        var endpoint = typeof(SaleEndpoints).GetMethod("CancelAsync", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(endpoint);

        var pending = Assert.IsAssignableFrom<Task<IResult>>(endpoint!.Invoke(null,
            [1001L, request, key.ToString(), handler, context, loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal(1001L, handler.Command!.SaleId);
        Assert.Equal("Customer changed mind", handler.Command.Reason);
        Assert.Equal(key, handler.Command.IdempotencyKey);
        Assert.Equal("EMP001", handler.Command.EmployeeCredentials!.EmployeeCode);
        Assert.Equal("secret", handler.Command.EmployeeCredentials.Password);
        body.Position = 0;
        using var json = await JsonDocument.ParseAsync(body);
        Assert.Equal("CANCELLED", json.RootElement.GetProperty("status").GetString());
        Assert.Equal("Customer changed mind", json.RootElement.GetProperty("reason").GetString());
        Assert.DoesNotContain("secret", json.RootElement.ToString(), StringComparison.Ordinal);
    }

    private sealed class StubSaleCancellationHandler : ISaleCancellationCommandHandler
    {
        public CancelSaleCommand? Command { get; private set; }

        public Task<SaleCancellationDto> HandleAsync(
            CancelSaleCommand command,
            CancellationToken cancellationToken = default)
        {
            Command = command;
            return Task.FromResult(new SaleCancellationDto(
                command.SaleId.ToString(), "CANCELLED", DateTime.UtcNow, 91,
                "Cancellation Employee", command.Reason!, 3));
        }
    }

    private sealed class StubSaleDeliveryHandler : ISaleDeliveryCommandHandler
    {
        public RecordSaleDeliveryCommand? Command { get; private set; }

        public Task<SaleDeliveryDto> HandleAsync(
            RecordSaleDeliveryCommand command,
            CancellationToken cancellationToken = default)
        {
            Command = command;
            return Task.FromResult(new SaleDeliveryDto(
                command.SaleId.ToString(), "DELIVERED", DateTime.UtcNow, 91, "Delivery Employee"));
        }
    }

    private sealed class StubPaymentReceiptHandler : IPaymentReceiptCommandHandler
    {
        public RecordSalePaymentCommand? Command { get; private set; }

        public Task<PaymentReceiptDto> HandleSaleAsync(
            RecordSalePaymentCommand command,
            CancellationToken cancellationToken = default)
        {
            Command = command;
            return Task.FromResult(new PaymentReceiptDto(
                "7001", "SALE", command.SaleId.ToString(), "PAYMENT", "SETTLED",
                20m, "EUR", DateTime.UtcNow, DateTime.UtcNow, 80m, []));
        }

        public Task<PaymentReceiptDto> HandleAsync(
            RecordServiceOrderPaymentCommand command,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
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
