using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PcHouseStore.Api;
using PcHouseStore.Application.Finance.PaymentReceipts;
using PcHouseStore.Application.Finance.ServiceDeposits;

namespace PcHouseStore.IntegrationTests;

public sealed class ServiceDepositReceiptHttpContractTests
{
    [Fact]
    public async Task ReceiptEndpoint_MapsAllocationsCredentialsAndReturnsCreatedReceipt()
    {
        var handler = new StubDepositHandler();
        var context = CreateContext();
        var request = new RecordServiceOrderPaymentHttpRequest(
            [
                new RecordServiceOrderPaymentAllocationHttpRequest("CASH", 10m, 10m, 0m, null),
                new RecordServiceOrderPaymentAllocationHttpRequest("CARD", 5m, null, null, "terminal-ref-1")
            ],
            "EMP001",
            "employee-secret");

        await ExecuteAsync(context, 1201, 350, request, Guid.NewGuid().ToString(), handler);

        Assert.Equal(201, context.Response.StatusCode);
        Assert.NotNull(handler.ReceiptCommand);
        Assert.Equal(1201, handler.ReceiptCommand.ServiceOrderId);
        Assert.Equal(350, handler.ReceiptCommand.ServiceDepositId);
        Assert.Equal("EMP001", handler.ReceiptCommand.EmployeeCredentials!.EmployeeCode);
        Assert.Equal(2, handler.ReceiptCommand.Allocations!.Count);
        Assert.Equal("CARD", handler.ReceiptCommand.Allocations[1].PaymentMethodCode);
        context.Response.Body.Position = 0;
        using var json = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal("901", json.RootElement.GetProperty("paymentTransactionId").GetString());
        Assert.Equal("350", json.RootElement.GetProperty("serviceDepositId").GetString());
        Assert.Equal(15m, json.RootElement.GetProperty("amountApplied").GetDecimal());
        Assert.Equal(25m, json.RootElement.GetProperty("availableHeld").GetDecimal());
    }

    [Fact]
    public async Task ReceiptEndpoint_MapsDepositBusinessErrors()
    {
        var handler = new StubDepositHandler(new ServiceDepositException(
            "deposit_target_exceeded",
            "The receipt would exceed the deposit target amount.",
            422));
        var context = CreateContext();

        await ExecuteAsync(
            context,
            1201,
            350,
            new RecordServiceOrderPaymentHttpRequest([], "EMP001", "employee-secret"),
            Guid.NewGuid().ToString(),
            handler);

        Assert.Equal(422, context.Response.StatusCode);
        context.Response.Body.Position = 0;
        using var json = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal("deposit_target_exceeded", json.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task ApplicationEndpoint_MapsOptionalItemAndReturnsUpdatedBalances()
    {
        var handler = new StubDepositHandler();
        var context = CreateContext();
        var request = new ApplyServiceDepositHttpRequest("4501", 25m, "EMP001", "employee-secret");

        await ExecuteApplicationAsync(context, 1201, 350, request, Guid.NewGuid().ToString(), handler);

        Assert.Equal(201, context.Response.StatusCode);
        Assert.NotNull(handler.ApplicationCommand);
        Assert.Equal(1201, handler.ApplicationCommand.ServiceOrderId);
        Assert.Equal(350, handler.ApplicationCommand.ServiceDepositId);
        Assert.Equal(4501, handler.ApplicationCommand.ServiceOrderItemId);
        Assert.Equal(25m, handler.ApplicationCommand.AmountApplied);
        Assert.Equal("EMP001", handler.ApplicationCommand.EmployeeCredentials!.EmployeeCode);
        context.Response.Body.Position = 0;
        using var json = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal("702", json.RootElement.GetProperty("id").GetString());
        Assert.Equal(25m, json.RootElement.GetProperty("availableHeld").GetDecimal());
        Assert.Equal(75m, json.RootElement.GetProperty("balanceDue").GetDecimal());
    }

    [Fact]
    public async Task ApplicationEndpoint_RejectsMalformedOptionalItemIdBeforeCallingHandler()
    {
        var handler = new StubDepositHandler();
        var context = CreateContext();

        await ExecuteApplicationAsync(
            context, 1201, 350,
            new ApplyServiceDepositHttpRequest("not-an-id", 25m, "EMP001", "employee-secret"),
            Guid.NewGuid().ToString(),
            handler);

        Assert.Equal(400, context.Response.StatusCode);
        Assert.Null(handler.ApplicationCommand);
    }

    private static async Task ExecuteApplicationAsync(
        DefaultHttpContext context,
        long serviceOrderId,
        long serviceDepositId,
        ApplyServiceDepositHttpRequest request,
        string idempotencyKey,
        IServiceDepositCommandHandler handler)
    {
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var method = typeof(ServiceOrderEndpoints).GetMethod(
            "ApplyDepositAsync",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(method);
        var pending = Assert.IsAssignableFrom<Task<IResult>>(method!.Invoke(null,
        [
            serviceOrderId,
            serviceDepositId,
            request,
            idempotencyKey,
            handler,
            context,
            loggerFactory,
            CancellationToken.None
        ]));
        await (await pending).ExecuteAsync(context);
    }

    [Fact]
    public async Task ForfeitureEndpoint_MapsReasonTermsEvidenceAndReturnsManagerAction()
    {
        var handler = new StubDepositHandler();
        var context = CreateContext();
        var request = new ForfeitServiceDepositHttpRequest(
            15m,
            "Customer accepted the disclosed non-recoverable supplier cost.",
            "Accepted terms snapshot",
            "supplier-invoice:INV-100",
            "MANAGER001",
            "manager-secret");

        await ExecuteForfeitureAsync(context, 1201, 350, request, Guid.NewGuid().ToString(), handler);

        Assert.Equal(201, context.Response.StatusCode);
        Assert.NotNull(handler.ForfeitureCommand);
        Assert.Equal(1201, handler.ForfeitureCommand.ServiceOrderId);
        Assert.Equal(350, handler.ForfeitureCommand.ServiceDepositId);
        Assert.Equal(15m, handler.ForfeitureCommand.Amount);
        Assert.Equal("supplier-invoice:INV-100", handler.ForfeitureCommand.EvidenceReference);
        Assert.Equal("MANAGER001", handler.ForfeitureCommand.EmployeeCredentials!.EmployeeCode);
        context.Response.Body.Position = 0;
        using var json = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal("803", json.RootElement.GetProperty("eventId").GetString());
        Assert.Equal(10m, json.RootElement.GetProperty("availableHeld").GetDecimal());
        Assert.Equal("PARTIALLY_DISPOSED", json.RootElement.GetProperty("depositStatus").GetString());
    }

    private static async Task ExecuteForfeitureAsync(
        DefaultHttpContext context,
        long serviceOrderId,
        long serviceDepositId,
        ForfeitServiceDepositHttpRequest request,
        string idempotencyKey,
        IServiceDepositCommandHandler handler)
    {
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var method = typeof(ServiceOrderEndpoints).GetMethod(
            "ForfeitDepositAsync",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(method);
        var pending = Assert.IsAssignableFrom<Task<IResult>>(method!.Invoke(null,
        [
            serviceOrderId,
            serviceDepositId,
            request,
            idempotencyKey,
            handler,
            context,
            loggerFactory,
            CancellationToken.None
        ]));
        await (await pending).ExecuteAsync(context);
    }

    private static DefaultHttpContext CreateContext()
    {
        var context = new DefaultHttpContext();
        context.RequestServices = new ServiceCollection()
            .AddLogging()
            .AddOptions<JsonOptions>()
            .Services.BuildServiceProvider();
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static async Task ExecuteAsync(
        DefaultHttpContext context,
        long serviceOrderId,
        long serviceDepositId,
        RecordServiceOrderPaymentHttpRequest request,
        string idempotencyKey,
        IServiceDepositCommandHandler handler)
    {
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var method = typeof(ServiceOrderEndpoints).GetMethod(
            "RecordDepositReceiptAsync",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(method);
        var pending = Assert.IsAssignableFrom<Task<IResult>>(method!.Invoke(null,
        [
            serviceOrderId,
            serviceDepositId,
            request,
            idempotencyKey,
            handler,
            context,
            loggerFactory,
            CancellationToken.None
        ]));
        await (await pending).ExecuteAsync(context);
    }

    private sealed class StubDepositHandler(Exception? exception = null) : IServiceDepositCommandHandler
    {
        public RecordServiceDepositReceiptCommand? ReceiptCommand { get; private set; }
        public ApplyServiceDepositCommand? ApplicationCommand { get; private set; }
        public ForfeitServiceDepositCommand? ForfeitureCommand { get; private set; }

        public Task<ServiceDepositDto> CreateAsync(
            CreateServiceDepositCommand command,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<DepositForfeitureDto> ForfeitAsync(
            ForfeitServiceDepositCommand command,
            CancellationToken cancellationToken = default)
        {
            ForfeitureCommand = command;
            if (exception is not null)
                return Task.FromException<DepositForfeitureDto>(exception);
            return Task.FromResult(new DepositForfeitureDto(
                "803", "350", command.Amount, 10m, "PARTIALLY_DISPOSED",
                command.Reason, command.TermsSnapshot, command.EvidenceReference,
                DateTime.UtcNow, 91, "Manager Snapshot"));
        }

        public Task<DepositApplicationDto> ApplyAsync(
            ApplyServiceDepositCommand command,
            CancellationToken cancellationToken = default)
        {
            ApplicationCommand = command;
            if (exception is not null)
                return Task.FromException<DepositApplicationDto>(exception);
            return Task.FromResult(new DepositApplicationDto(
                "702", "350", "1201", command.ServiceOrderItemId?.ToString(),
                command.AmountApplied, 25m, "PARTIALLY_DISPOSED", 75m,
                DateTime.UtcNow, 91, "Snapshot Employee"));
        }

        public Task<ServiceDepositReceiptDto> RecordReceiptAsync(
            RecordServiceDepositReceiptCommand command,
            CancellationToken cancellationToken = default)
        {
            ReceiptCommand = command;
            if (exception is not null)
                return Task.FromException<ServiceDepositReceiptDto>(exception);
            var now = DateTime.UtcNow;
            return Task.FromResult(new ServiceDepositReceiptDto(
                "901", "350", "DEPOSIT_RECEIPT", "SETTLED", 15m, "EUR",
                now, now, 25m, "PARTIALLY_FUNDED", []));
        }
    }
}
