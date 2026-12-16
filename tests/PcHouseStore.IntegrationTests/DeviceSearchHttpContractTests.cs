using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using PcHouseStore.Api;

namespace PcHouseStore.IntegrationTests;

public sealed class DeviceSearchHttpContractTests
{
    [Fact]
    public async Task SearchEndpoint_RejectsInvalidPagination()
    {
        var context = CreateContext();
        var request = new DirectoryQuery("Dell", Page: 0, PageSize: 25);
        var search = typeof(DeviceEndpoints).GetMethod(
            "SearchAsync",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(search);

        var pending = Assert.IsAssignableFrom<Task<IResult>>(
            search!.Invoke(null,
                [request, new ClaimsPrincipal(new ClaimsIdentity()), null!, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
    }

    [Fact]
    public async Task SearchEndpoint_RequiresCompanyScopedShopSession()
    {
        var context = CreateContext();
        var search = typeof(DeviceEndpoints).GetMethod(
            "SearchAsync",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(search);

        var pending = Assert.IsAssignableFrom<Task<IResult>>(
            search!.Invoke(null,
                [new DirectoryQuery(), new ClaimsPrincipal(new ClaimsIdentity()), null!, CancellationToken.None]));
        await (await pending).ExecuteAsync(context);

        Assert.Equal(StatusCodes.Status401Unauthorized, context.Response.StatusCode);
    }

    private static DefaultHttpContext CreateContext()
    {
        var context = new DefaultHttpContext();
        context.RequestServices = new ServiceCollection()
            .AddLogging()
            .AddOptions<JsonOptions>()
            .Services
            .BuildServiceProvider();
        context.Response.Body = new MemoryStream();
        return context;
    }
}
