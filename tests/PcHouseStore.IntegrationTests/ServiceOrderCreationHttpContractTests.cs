using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PcHouseStore.Api;
using PcHouseStore.Application.ServiceOrders.Creation;
using PcHouseStore.Application.ServiceOrders.Diagnosis;
using PcHouseStore.Application.ServiceOrders.History;
using PcHouseStore.Application.ServiceOrders.StartWork;
using PcHouseStore.Application.ServiceOrders.MarkNotFixed;

namespace PcHouseStore.IntegrationTests;

public sealed class ServiceOrderCreationHttpContractTests
{
    [Fact]
    public async Task HistoryEndpoint_UsesFiltersAndReturnsContextOnlyMarker()
    {
        var dto = new ServiceOrderHistoryPageDto(
            [new ServiceOrderHistoryEntryDto(1, "MANUAL_NOTE", "note", "Employee", "Shop", DateTime.UtcNow, true, [])], "cursor");
        var handler = new StubHistoryHandler(dto);
        var context = new DefaultHttpContext();
        context.Request.QueryString = new QueryString("?historyCursor=cursor&entryType=manual_note&entryType=creation&employeeId=8&shopId=9&fromDate=2026-12-01&toDate=2026-12-09");
        using var services = new ServiceCollection().AddLogging().AddOptions<JsonOptions>().Services.BuildServiceProvider();
        context.RequestServices = services;
        await using var body = new MemoryStream();
        context.Response.Body = body;
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var get = typeof(ServiceOrderEndpoints).GetMethod("GetHistoryAsync", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(get);
        var pending = Assert.IsAssignableFrom<Task<IResult>>(get!.Invoke(null,
            [77L, context, handler, loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal(77, handler.Query!.ServiceOrderId);
        Assert.Equal(["manual_note", "creation"], handler.Query.Filters!.EntryTypes);
        Assert.Equal(8, handler.Query.Filters.EmployeeId);
        Assert.Equal(9, handler.Query.Filters.ShopId);
        Assert.Equal("cursor", handler.Query.Cursor);
        body.Position = 0;
        using var json = await JsonDocument.ParseAsync(body);
        Assert.True(json.RootElement.GetProperty("items")[0].GetProperty("isContextOnly").GetBoolean());
    }

    [Fact]
    public async Task HistoryEndpoint_RejectsMalformedDate()
    {
        var context = new DefaultHttpContext();
        context.Request.QueryString = new QueryString("?fromDate=12-01-2026");
        using var services = new ServiceCollection().AddLogging().AddOptions<JsonOptions>().Services.BuildServiceProvider();
        context.RequestServices = services;
        await using var body = new MemoryStream();
        context.Response.Body = body;
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var get = typeof(ServiceOrderEndpoints).GetMethod("GetHistoryAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        var pending = Assert.IsAssignableFrom<Task<IResult>>(get.Invoke(null,
            [77L, context, new StubHistoryHandler(new([], null)), loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);
        Assert.Equal(400, context.Response.StatusCode);
    }

    [Theory]
    [InlineData("unauthorized", 401, "shop_session_required")]
    [InlineData("not_found", 404, "service_order_history_not_found")]
    [InlineData("cursor", 400, "invalid_cursor")]
    public async Task HistoryEndpoint_MapsAuthorizationScopeAndCursorErrors(string failure, int status, string code)
    {
        Exception exception = failure switch
        {
            "unauthorized" => new UnauthorizedAccessException(),
            "not_found" => new ServiceOrderHistoryNotFoundException(),
            _ => new InvalidServiceOrderHistoryCursorException()
        };
        var context = new DefaultHttpContext();
        using var services = new ServiceCollection().AddLogging().AddOptions<JsonOptions>().Services.BuildServiceProvider();
        context.RequestServices = services;
        await using var body = new MemoryStream();
        context.Response.Body = body;
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var get = typeof(ServiceOrderEndpoints).GetMethod("GetHistoryAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        var pending = Assert.IsAssignableFrom<Task<IResult>>(get.Invoke(null,
            [77L, context, new StubHistoryHandler(new([], null), exception), loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(status, context.Response.StatusCode);
        body.Position = 0;
        using var json = await JsonDocument.ParseAsync(body);
        Assert.Equal(code, json.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task CreateEndpoint_Returns201WithCompleteBodyAndNoLocationHeader()
    {
        var resource = new ServiceOrderCreatedDto(
            "1001", 7, "CREATED", null, DateTime.UtcNow,
            new("20", "Customer Name", "+353000000000"),
            new("30", "Brand", "Model", "Serial"),
            [new("40", "SERVICE", "50", "Repair", "Repair service", 1, 50m, 50m)],
            [new("60", "Broken screen")], null, 50m, 50m,
            [new("70", "Created by Employee.", "Employee", DateTime.UtcNow, "CREATION")]);
        var handler = new StubCreationHandler(new ServiceOrderCreationResult(201, resource));
        var context = new DefaultHttpContext();
        using var services = new ServiceCollection().AddLogging().AddOptions<JsonOptions>().Services.BuildServiceProvider();
        context.RequestServices = services;
        await using var body = new MemoryStream();
        context.Response.Body = body;
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var request = new CreateServiceOrderHttpRequest(
            "10", "30", null, ["60"], [new CreateServiceOrderLineHttpRequest("50", 1)],
            null, null, "EMP001", "secret");
        var create = typeof(ServiceOrderEndpoints).GetMethod("CreateAsync", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(create);
        var pending = Assert.IsAssignableFrom<Task<IResult>>(create!.Invoke(null,
            [request, Guid.NewGuid().ToString(), handler, context, loggerFactory, CancellationToken.None]));

        var result = await pending;
        await result.ExecuteAsync(context);

        Assert.Equal(201, context.Response.StatusCode);
        Assert.False(context.Response.Headers.ContainsKey("Location"));
        body.Position = 0;
        using var json = await JsonDocument.ParseAsync(body);
        var root = json.RootElement;
        Assert.Equal("1001", root.GetProperty("id").GetString());
        Assert.Equal("CREATED", root.GetProperty("status").GetString());
        Assert.Equal("20", root.GetProperty("customer").GetProperty("id").GetString());
        Assert.Single(root.GetProperty("lines").EnumerateArray());
        Assert.Single(root.GetProperty("faults").EnumerateArray());
        Assert.Single(root.GetProperty("history").EnumerateArray());
    }

    [Fact]
    public async Task CreateEndpoint_ReturnsDocumentedBusinessErrorEnvelope()
    {
        var handler = new StubCreationHandler(exception: new ServiceOrderCreationException(
            "business_rule_violation", "The ServiceOrder cannot be created.", 422,
            [new("badSector", "required", "Bad-sector count is required.")]));
        var context = new DefaultHttpContext();
        using var services = new ServiceCollection().AddLogging().AddOptions<JsonOptions>().Services.BuildServiceProvider();
        context.RequestServices = services;
        await using var body = new MemoryStream();
        context.Response.Body = body;
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var request = new CreateServiceOrderHttpRequest(
            "10", "30", null, ["60"], [new CreateServiceOrderLineHttpRequest("50", 1)],
            null, null, "EMP001", "secret");
        var create = typeof(ServiceOrderEndpoints).GetMethod("CreateAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        var pending = Assert.IsAssignableFrom<Task<IResult>>(create.Invoke(null,
            [request, Guid.NewGuid().ToString(), handler, context, loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(422, context.Response.StatusCode);
        Assert.False(context.Response.Headers.ContainsKey("Location"));
        body.Position = 0;
        using var json = await JsonDocument.ParseAsync(body);
        Assert.Equal("business_rule_violation", json.RootElement.GetProperty("code").GetString());
        Assert.Equal("badSector", json.RootElement.GetProperty("errors")[0].GetProperty("field").GetString());
        Assert.DoesNotContain("secret", json.RootElement.ToString(), StringComparison.Ordinal);
    }


    [Fact]
    public async Task StartWorkEndpoint_Returns200AndDoesNotExposeEmployeeCredentials()
    {
        var dto = CreateStartWorkResponse("123", "Verified Employee");
        var handler = new StubStartWorkHandler(new ServiceOrderStartWorkResult(200, dto));
        var context = new DefaultHttpContext();
        using var services = new ServiceCollection().AddLogging().AddOptions<JsonOptions>().Services.BuildServiceProvider();
        context.RequestServices = services;
        await using var body = new MemoryStream();
        context.Response.Body = body;
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var request = new StartServiceOrderWorkHttpRequest("EMP001", "secret");
        var method = typeof(ServiceOrderEndpoints).GetMethod("StartWorkAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        var pending = Assert.IsAssignableFrom<Task<IResult>>(method.Invoke(null,
            [123L, request, Guid.NewGuid().ToString(), handler, context, loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal(123, handler.Command!.ServiceOrderId);
        Assert.Equal("EMP001", handler.Command.EmployeeCredentials!.EmployeeCode);
        body.Position = 0;
        using var json = await JsonDocument.ParseAsync(body);
        Assert.Equal("123", json.RootElement.GetProperty("id").GetString());
        Assert.Equal(123, json.RootElement.GetProperty("displayNumber").GetInt64());
        Assert.Equal("CREATED", json.RootElement.GetProperty("previousStatus").GetString());
        Assert.Equal("IN_PROGRESS", json.RootElement.GetProperty("status").GetString());
        Assert.Equal("Verified Employee", json.RootElement.GetProperty("updatedBy").GetProperty("name").GetString());
        Assert.Equal("SERVICE_ORDER_STARTED", json.RootElement.GetProperty("event").GetProperty("eventType").GetString());
        Assert.Equal("Work started by Verified Employee.", json.RootElement.GetProperty("note").GetProperty("text").GetString());
        Assert.DoesNotContain("secret", json.RootElement.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task StartWorkEndpoint_RejectsInvalidIdempotencyKeyBeforeHandler()
    {
        var handler = new StubStartWorkHandler(new ServiceOrderStartWorkResult(
            200,
            CreateStartWorkResponse("123", "Employee")));
        var context = new DefaultHttpContext();
        using var services = new ServiceCollection().AddLogging().AddOptions<JsonOptions>().Services.BuildServiceProvider();
        context.RequestServices = services;
        await using var body = new MemoryStream();
        context.Response.Body = body;
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var method = typeof(ServiceOrderEndpoints).GetMethod("StartWorkAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        var pending = Assert.IsAssignableFrom<Task<IResult>>(method.Invoke(null,
            [123L, new StartServiceOrderWorkHttpRequest("EMP001", "secret"), "not-a-guid", handler, context, loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(400, context.Response.StatusCode);
        Assert.Null(handler.Command);
    }

    [Fact]
    public async Task DiagnosisEndpoint_Returns201WithDiagnosisAndNoteAndDoesNotExposeCredentials()
    {
        var now = DateTime.UtcNow;
        var dto = new ServiceOrderDiagnosisDto(
            "501", "123", "SERVICE_ORDER_DIAGNOSIS_RECORDED", "HDD health is degraded.", now,
            new("91", "Verified Employee"),
            new("601", "Diagnosis recorded by Verified Employee.", now));
        var handler = new StubDiagnosisHandler(new ServiceOrderDiagnosisResult(201, dto));
        var context = new DefaultHttpContext();
        using var services = new ServiceCollection().AddLogging().AddOptions<JsonOptions>().Services.BuildServiceProvider();
        context.RequestServices = services;
        await using var body = new MemoryStream();
        context.Response.Body = body;
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var request = new RecordServiceOrderDiagnosisHttpRequest("EMP001", "secret", "  HDD health is degraded.  ");
        var method = typeof(ServiceOrderEndpoints).GetMethod("RecordDiagnosisAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        var pending = Assert.IsAssignableFrom<Task<IResult>>(method.Invoke(null,
            [123L, request, Guid.NewGuid().ToString(), handler, context, loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(201, context.Response.StatusCode);
        Assert.Equal(123, handler.Command!.ServiceOrderId);
        Assert.Equal("  HDD health is degraded.  ", handler.Command.Description);
        body.Position = 0;
        using var json = await JsonDocument.ParseAsync(body);
        Assert.Equal("SERVICE_ORDER_DIAGNOSIS_RECORDED", json.RootElement.GetProperty("eventType").GetString());
        Assert.Equal("HDD health is degraded.", json.RootElement.GetProperty("description").GetString());
        Assert.Equal("Diagnosis recorded by Verified Employee.", json.RootElement.GetProperty("note").GetProperty("text").GetString());
        Assert.DoesNotContain("secret", json.RootElement.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task DiagnosisEndpoint_RejectsInvalidIdempotencyKeyBeforeHandler()
    {
        var handler = new StubDiagnosisHandler(new ServiceOrderDiagnosisResult(201,
            new ServiceOrderDiagnosisDto("501", "123", "SERVICE_ORDER_DIAGNOSIS_RECORDED", "Diagnosis", DateTime.UtcNow,
                new("91", "Employee"), new("601", "Diagnosis recorded by Employee.", DateTime.UtcNow))));
        var context = new DefaultHttpContext();
        using var services = new ServiceCollection().AddLogging().AddOptions<JsonOptions>().Services.BuildServiceProvider();
        context.RequestServices = services;
        await using var body = new MemoryStream();
        context.Response.Body = body;
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var method = typeof(ServiceOrderEndpoints).GetMethod("RecordDiagnosisAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        var pending = Assert.IsAssignableFrom<Task<IResult>>(method.Invoke(null,
            [123L, new RecordServiceOrderDiagnosisHttpRequest("EMP001", "secret", "Diagnosis"), "not-a-guid", handler, context, loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(400, context.Response.StatusCode);
        Assert.Null(handler.Command);
    }

    [Fact]
    public async Task MarkNotFixedEndpoint_Returns200WithTechnicalOutcomeAndDoesNotExposeCredentials()
    {
        var dto = new ServiceOrderMarkedNotFixedDto("123", "NOT_FIXED", "NOT_FIXED", DateTime.UtcNow, "Verified Employee");
        var handler = new StubMarkNotFixedHandler(new ServiceOrderMarkNotFixedResult(200, dto));
        var context = new DefaultHttpContext();
        using var services = new ServiceCollection().AddLogging().AddOptions<JsonOptions>().Services.BuildServiceProvider();
        context.RequestServices = services;
        await using var body = new MemoryStream();
        context.Response.Body = body;
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var request = new MarkServiceOrderNotFixedHttpRequest("EMP001", "secret");
        var method = typeof(ServiceOrderEndpoints).GetMethod("MarkNotFixedAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        var pending = Assert.IsAssignableFrom<Task<IResult>>(method.Invoke(null,
            [123L, request, Guid.NewGuid().ToString(), handler, context, loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal(123, handler.Command!.ServiceOrderId);
        Assert.Equal("EMP001", handler.Command.EmployeeCredentials!.EmployeeCode);
        body.Position = 0;
        using var json = await JsonDocument.ParseAsync(body);
        Assert.Equal("NOT_FIXED", json.RootElement.GetProperty("status").GetString());
        Assert.Equal("NOT_FIXED", json.RootElement.GetProperty("technicalOutcome").GetString());
        Assert.DoesNotContain("secret", json.RootElement.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task MarkNotFixedEndpoint_RejectsInvalidIdempotencyKeyBeforeHandler()
    {
        var handler = new StubMarkNotFixedHandler(new ServiceOrderMarkNotFixedResult(200,
            new ServiceOrderMarkedNotFixedDto("123", "NOT_FIXED", "NOT_FIXED", DateTime.UtcNow, "Employee")));
        var context = new DefaultHttpContext();
        using var services = new ServiceCollection().AddLogging().AddOptions<JsonOptions>().Services.BuildServiceProvider();
        context.RequestServices = services;
        await using var body = new MemoryStream();
        context.Response.Body = body;
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var method = typeof(ServiceOrderEndpoints).GetMethod("MarkNotFixedAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        var pending = Assert.IsAssignableFrom<Task<IResult>>(method.Invoke(null,
            [123L, new MarkServiceOrderNotFixedHttpRequest("EMP001", "secret"), "not-a-guid", handler, context, loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(400, context.Response.StatusCode);
        Assert.Null(handler.Command);
    }

    private sealed class StubMarkNotFixedHandler(
        ServiceOrderMarkNotFixedResult? result = null,
        Exception? exception = null) : IServiceOrderMarkNotFixedCommandHandler
    {
        public MarkServiceOrderNotFixedCommand? Command { get; private set; }

        public Task<ServiceOrderMarkNotFixedResult> HandleAsync(
            MarkServiceOrderNotFixedCommand command,
            CancellationToken cancellationToken = default)
        {
            Command = command;
            return exception is not null
                ? Task.FromException<ServiceOrderMarkNotFixedResult>(exception)
                : Task.FromResult(result!);
        }
    }

    private sealed class StubDiagnosisHandler(ServiceOrderDiagnosisResult? result = null, Exception? exception = null) : IServiceOrderDiagnosisCommandHandler
    {
        public RecordServiceOrderDiagnosisCommand? Command { get; private set; }
        public Task<ServiceOrderDiagnosisResult> HandleAsync(RecordServiceOrderDiagnosisCommand command, CancellationToken cancellationToken = default)
        {
            Command = command;
            return exception is not null ? Task.FromException<ServiceOrderDiagnosisResult>(exception) : Task.FromResult(result!);
        }
    }

    private static ServiceOrderStatusResponse CreateStartWorkResponse(string id, string employeeName)
    {
        var now = DateTime.UtcNow;
        return new ServiceOrderStatusResponse(
            id,
            123,
            "CREATED",
            "IN_PROGRESS",
            null,
            now,
            new ServiceOrderStatusEmployeeDto("91", employeeName),
            new ServiceOrderStatusEventDto("501", "SERVICE_ORDER_STARTED", now),
            new ServiceOrderStatusNoteDto("601", $"Work started by {employeeName}.", now));
    }

    private sealed class StubStartWorkHandler(ServiceOrderStartWorkResult? result = null, Exception? exception = null) : IServiceOrderStartWorkCommandHandler
    {
        public StartServiceOrderWorkCommand? Command { get; private set; }
        public Task<ServiceOrderStartWorkResult> HandleAsync(StartServiceOrderWorkCommand command, CancellationToken cancellationToken = default)
        {
            Command = command;
            return exception is not null ? Task.FromException<ServiceOrderStartWorkResult>(exception) : Task.FromResult(result!);
        }
    }

    private sealed class StubCreationHandler(ServiceOrderCreationResult? result = null, Exception? exception = null) : IServiceOrderCreationCommandHandler
    {
        public Task<ServiceOrderCreationResult> HandleAsync(
            CreateServiceOrderCommand command,
            CancellationToken cancellationToken = default) => exception is not null
                ? Task.FromException<ServiceOrderCreationResult>(exception)
                : Task.FromResult(result!);
    }

    private sealed class StubHistoryHandler(ServiceOrderHistoryPageDto result, Exception? exception = null) : IServiceOrderHistoryQueryHandler
    {
        public ServiceOrderHistoryQuery? Query { get; private set; }
        public Task<ServiceOrderHistoryPageDto> HandleAsync(ServiceOrderHistoryQuery query, CancellationToken cancellationToken = default)
        {
            Query = query;
            return exception is not null
                ? Task.FromException<ServiceOrderHistoryPageDto>(exception)
                : Task.FromResult(result);
        }
    }
}
