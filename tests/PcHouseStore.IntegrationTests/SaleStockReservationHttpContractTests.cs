using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PcHouseStore.Api;
using PcHouseStore.Application.Sales.Stock;
using PcHouseStore.Application.Security;

namespace PcHouseStore.IntegrationTests;

public sealed class SaleStockReservationHttpContractTests
{
    [Fact]
    public async Task ReserveEndpoint_ParsesEmployeeChallengeAndReturnsReservationResult()
    {
        var handler = new StubHandler(new SaleStockReservationResult("1001", "2001", 2, 2, 3, "3001", "4001"));
        var context = CreateContext();
        var request = new ReserveSaleStockHttpRequest(2, "EMP001", "secret");
        var key = Guid.NewGuid();
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var method = typeof(SaleStockReservationEndpoints).GetMethod("ReserveAsync", BindingFlags.Static | BindingFlags.NonPublic)!;

        var pending = Assert.IsAssignableFrom<Task<IResult>>(method.Invoke(null,
            [1001L, 2001L, request, key.ToString(), handler, context, loggerFactory, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(200, context.Response.StatusCode);
        Assert.Equal(EmployeeProtectedOperation.SaleStock, handler.Operation);
        Assert.Equal(key, handler.ReserveCommand!.IdempotencyKey);
        Assert.Equal("EMP001", handler.ReserveCommand.EmployeeCredentials!.EmployeeCode);
        Assert.Equal("secret", handler.ReserveCommand.EmployeeCredentials.Password);
        Assert.Equal(1001L, handler.ReserveCommand.SaleId);
        Assert.Equal(2001L, handler.ReserveCommand.SaleItemId);
        ((MemoryStream)context.Response.Body).Position = 0;
        using var json = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal(2, json.RootElement.GetProperty("reservedQuantity").GetInt32());
        Assert.DoesNotContain("secret", json.RootElement.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReleaseEndpoint_RejectsInvalidKeyAndMapsDomainErrors()
    {
        var handler = new StubHandler(exception: new SaleStockReservationException(
            "release_exceeds_active_reservation", "Release quantity exceeds active reservation.", 422));
        var context = CreateContext();
        var request = new ReleaseSaleStockHttpRequest(1, "EMP001", "secret");
        using var loggerFactory = LoggerFactory.Create(_ => { });
        var method = typeof(SaleStockReservationEndpoints).GetMethod("ReleaseAsync", BindingFlags.Static | BindingFlags.NonPublic)!;

        var invalidKey = Assert.IsAssignableFrom<Task<IResult>>(method.Invoke(null,
            [1001L, 2001L, request, "invalid", handler, context, loggerFactory, CancellationToken.None]));
        await (await invalidKey).ExecuteAsync(context);
        Assert.Equal(400, context.Response.StatusCode);
        Assert.Null(handler.ReleaseCommand);

        context.Response.Clear();
        ((MemoryStream)context.Response.Body).SetLength(0);
        ((MemoryStream)context.Response.Body).Position = 0;
        var validKey = Assert.IsAssignableFrom<Task<IResult>>(method.Invoke(null,
            [1001L, 2001L, request, Guid.NewGuid().ToString(), handler, context, loggerFactory, CancellationToken.None]));
        await (await validKey).ExecuteAsync(context);
        Assert.Equal(422, context.Response.StatusCode);
        ((MemoryStream)context.Response.Body).Position = 0;
        using var json = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal("release_exceeds_active_reservation", json.RootElement.GetProperty("code").GetString());
        Assert.DoesNotContain("secret", json.RootElement.ToString(), StringComparison.Ordinal);
    }

    private static DefaultHttpContext CreateContext()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.ConfigureHttpJsonOptions(_ => { });
        var context = new DefaultHttpContext
        {
            RequestServices = services.BuildServiceProvider()
        };
        context.Response.Body = new MemoryStream();
        return context;
    }

    private sealed class StubHandler(
        SaleStockReservationResult? result = null,
        SaleStockReservationException? exception = null) : ISaleStockReservationCommandHandler
    {
        public ReserveSaleStockCommand? ReserveCommand { get; private set; }
        public ReleaseSaleStockCommand? ReleaseCommand { get; private set; }
        public EmployeeProtectedOperation Operation { get; private set; }

        public Task<SaleStockReservationResult> ReserveAsync(
            ReserveSaleStockCommand command,
            CancellationToken cancellationToken = default)
        {
            ReserveCommand = command;
            Operation = EmployeeProtectedOperation.SaleStock;
            if (exception is not null) throw exception;
            return Task.FromResult(result!);
        }

        public Task<SaleStockReservationResult> ReleaseAsync(
            ReleaseSaleStockCommand command,
            CancellationToken cancellationToken = default)
        {
            ReleaseCommand = command;
            Operation = EmployeeProtectedOperation.SaleStock;
            if (exception is not null) throw exception;
            return Task.FromResult(result!);
        }
    }
}
