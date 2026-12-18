using PcHouseStore.Application.Finance.Reconciliation;
using PcHouseStore.Application.Security;

namespace PcHouseStore.Api;

public static class FinancialReconciliationEndpoints
{
    public static IEndpointRouteBuilder MapFinancialReconciliationEndpoints(this IEndpointRouteBuilder routes)
    {
        var reconciliation = routes.MapGroup("/api/v1/finance/reconciliation")
            .RequireAuthorization("ShopApi");
        reconciliation.MapPost("/service-order-balances", RunServiceOrderBalanceCheckAsync);
        return routes;
    }

    private static async Task<IResult> RunServiceOrderBalanceCheckAsync(
        RunServiceOrderBalanceReconciliationHttpRequest? request,
        IFinancialReconciliationCommandHandler handler,
        HttpContext context,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (request is null)
            return Results.Json(new { code = "invalid_request", message = "A request body is required." }, statusCode: 400);

        try
        {
            var result = await handler.RunServiceOrderBalanceCheckAsync(
                new RunServiceOrderBalanceReconciliationCommand(
                    request.EmployeeCode is null || request.EmployeePassword is null
                        ? null
                        : new EmployeeCredentialChallenge(request.EmployeeCode, request.EmployeePassword)),
                cancellationToken);
            return Results.Ok(result);
        }
        catch (FinancialReconciliationException exception)
        {
            return Results.Json(new { code = exception.Code, message = exception.Message },
                statusCode: exception.StatusCode);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("FinancialReconciliation").LogError(exception,
                "Service Order balance reconciliation failed. TraceId: {TraceId}", context.TraceIdentifier);
            return Results.Json(new
            {
                code = "internal_error",
                message = "The financial reconciliation could not be completed.",
                traceId = context.TraceIdentifier
            }, statusCode: 500);
        }
    }
}

public sealed record RunServiceOrderBalanceReconciliationHttpRequest(
    string? EmployeeCode, string? EmployeePassword);
