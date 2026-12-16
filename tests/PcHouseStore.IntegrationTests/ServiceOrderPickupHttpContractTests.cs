using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PcHouseStore.Api;
using PcHouseStore.Application.ServiceOrders.Pickup;

namespace PcHouseStore.IntegrationTests;

public sealed class ServiceOrderPickupHttpContractTests
{
    [Fact]
    public async Task PickupEndpointMapsCommandAndReturnsPickedResponse()
    {
        var handler = new StubPickupHandler();
        var context = CreateContext();
        var key = Guid.NewGuid();

        await ExecuteAsync(context, 123, new PickUpServiceOrderHttpRequest(
            "EMP001", "employee-secret",
            [new ServiceOrderPickupPartUsageHttpRequest("501", 2), new ServiceOrderPickupPartUsageHttpRequest("502", 0)]),
            key.ToString(), handler);

        Assert.Equal(200, context.Response.StatusCode);
        Assert.NotNull(handler.Command);
        Assert.Equal(123, handler.Command.ServiceOrderId);
        Assert.Equal(key, handler.Command.IdempotencyKey);
        Assert.Equal(2, handler.Command.PartUsage[0].UsedQuantity);
        Assert.Equal(502, handler.Command.PartUsage[1].ReservationLineId);
        Assert.Equal("EMP001", handler.Command.EmployeeCredentials!.EmployeeCode);
    }

    [Fact]
    public async Task PickupEndpointRejectsInvalidIdempotencyKeyBeforeCallingHandler()
    {
        var handler = new StubPickupHandler();
        var context = CreateContext();

        await ExecuteAsync(context, 123, new PickUpServiceOrderHttpRequest("EMP001", "secret", []),
            "not-a-uuid", handler);

        Assert.Equal(400, context.Response.StatusCode);
        Assert.Null(handler.Command);
    }

    [Fact]
    public async Task PickupEndpointRejectsInvalidReservationLineBeforeCallingHandler()
    {
        var handler = new StubPickupHandler();
        var context = CreateContext();

        await ExecuteAsync(context, 123, new PickUpServiceOrderHttpRequest("EMP001", "secret",
            [new ServiceOrderPickupPartUsageHttpRequest("bad-id", 1)]),
            Guid.NewGuid().ToString(), handler);

        Assert.Equal(422, context.Response.StatusCode);
        Assert.Null(handler.Command);
    }

    private static DefaultHttpContext CreateContext()
    {
        var context = new DefaultHttpContext();
        context.RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider();
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static async Task ExecuteAsync(
        DefaultHttpContext context,
        long serviceOrderId,
        PickUpServiceOrderHttpRequest? request,
        string? idempotencyKey,
        IServiceOrderPickupCommandHandler handler)
    {
        var method = typeof(ServiceOrderEndpoints).GetMethod("PickUpAsync", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(method);
        var pending = Assert.IsAssignableFrom<Task<IResult>>(method!.Invoke(null,
            [serviceOrderId, request, idempotencyKey, handler, context,
                LoggerFactory.Create(_ => { }), CancellationToken.None]));
        await (await pending).ExecuteAsync(context);
    }

    private sealed class StubPickupHandler : IServiceOrderPickupCommandHandler
    {
        public PickUpServiceOrderCommand? Command { get; private set; }

        public Task<ServiceOrderPickupResponse> HandleAsync(
            PickUpServiceOrderCommand command,
            CancellationToken cancellationToken = default)
        {
            Command = command;
            return Task.FromResult(new ServiceOrderPickupResponse(
                command.ServiceOrderId.ToString(), 22, "NOT_FIXED", "PICKED", "NOT_FIXED",
                DateTime.UtcNow, "Verified Employee", []));
        }
    }
}
