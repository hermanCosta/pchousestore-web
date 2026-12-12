using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PcHouseStore.Api;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.History;

namespace PcHouseStore.IntegrationTests;

public sealed class ServiceOrderHistoryNoteHttpContractTests
{
    [Fact]
    public async Task AddNoteEndpointCommitsStagedNoteAndReturnsNoContent()
    {
        var handler = new StubNoteHandler();
        var committer = new StubCommitter();
        var context = CreateContext();

        await ExecuteAsync(context, 123, new AddServiceOrderHistoryNoteHttpRequest(
            "EMP001", "employee-secret", "  Customer requested a call  "), handler, committer);

        Assert.Equal(204, context.Response.StatusCode);
        Assert.NotNull(handler.Command);
        Assert.Equal(123, handler.Command.ServiceOrderId);
        Assert.Equal("  Customer requested a call  ", handler.Command.Description);
        Assert.Equal("EMP001", handler.Command.EmployeeCredentials.EmployeeCode);
        Assert.Equal("employee-secret", handler.Command.EmployeeCredentials.Password);
        Assert.Equal(1, committer.CommitCount);
    }

    [Fact]
    public async Task AddNoteEndpointDoesNotCommitWhenCommandIsRejected()
    {
        var handler = new StubNoteHandler(new ServiceOrderHistoryNoteException(
            "action_not_permitted", "The employee is not permitted.", 403));
        var committer = new StubCommitter();
        var context = CreateContext();

        await ExecuteAsync(context, 123, new AddServiceOrderHistoryNoteHttpRequest(
            "EMP001", "employee-secret", "A note"), handler, committer);

        Assert.Equal(403, context.Response.StatusCode);
        Assert.Equal(0, committer.CommitCount);
        context.Response.Body.Position = 0;
        using var json = await System.Text.Json.JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal("action_not_permitted", json.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task AddNoteEndpointMapsInvalidNoteToUnprocessableEntity()
    {
        var handler = new StubNoteHandler(new ServiceOrderHistoryValidationException(
            [new("Description", "required", "A History note requires text.")]));
        var committer = new StubCommitter();
        var context = CreateContext();

        await ExecuteAsync(context, 123, new AddServiceOrderHistoryNoteHttpRequest(
            "EMP001", "employee-secret", " "), handler, committer);

        Assert.Equal(422, context.Response.StatusCode);
        Assert.Equal(0, committer.CommitCount);
    }

    [Fact]
    public async Task AddNoteEndpointRejectsMissingBodyBeforeCallingHandler()
    {
        var handler = new StubNoteHandler();
        var committer = new StubCommitter();
        var context = CreateContext();

        await ExecuteAsync(context, 123, null, handler, committer);

        Assert.Equal(400, context.Response.StatusCode);
        Assert.Null(handler.Command);
        Assert.Equal(0, committer.CommitCount);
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
        AddServiceOrderHistoryNoteHttpRequest? request,
        IServiceOrderHistoryNoteCommandHandler handler,
        IServiceOrderHistoryCommitter committer)
    {
        var method = typeof(ServiceOrderEndpoints).GetMethod("AddHistoryNoteAsync", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(method);
        var pending = Assert.IsAssignableFrom<Task<IResult>>(method!.Invoke(null,
            [serviceOrderId, request, handler, committer, context, LoggerFactory.Create(_ => { }), CancellationToken.None]));
        await (await pending).ExecuteAsync(context);
    }

    private sealed class StubNoteHandler(Exception? exception = null) : IServiceOrderHistoryNoteCommandHandler
    {
        public AddServiceOrderHistoryNoteCommand? Command { get; private set; }

        public Task HandleAsync(AddServiceOrderHistoryNoteCommand command, CancellationToken cancellationToken = default)
        {
            Command = command;
            return exception is null ? Task.CompletedTask : Task.FromException(exception);
        }
    }

    private sealed class StubCommitter : IServiceOrderHistoryCommitter
    {
        public int CommitCount { get; private set; }

        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            CommitCount++;
            return Task.CompletedTask;
        }
    }
}
