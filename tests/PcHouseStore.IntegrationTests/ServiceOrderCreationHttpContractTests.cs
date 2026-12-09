using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PcHouseStore.Api;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.IntegrationTests;

public sealed class ServiceOrderCreationHttpContractTests
{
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

    private sealed class StubCreationHandler(ServiceOrderCreationResult result) : IServiceOrderCreationCommandHandler
    {
        public Task<ServiceOrderCreationResult> HandleAsync(
            CreateServiceOrderCommand command,
            CancellationToken cancellationToken = default) => Task.FromResult(result);
    }
}
