using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.Application.ServiceOrders.Cancellation;

public sealed record CancelServiceOrderCommand(
    long ServiceOrderId,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record ServiceOrderCancelledDto(
    string Id,
    string Status,
    DateTime CancelledAtUtc,
    string EmployeeName,
    int ReleasedReservationQuantity);

public sealed record ServiceOrderCancellationResult(int StatusCode, ServiceOrderCancelledDto Resource);

public sealed class ServiceOrderCancellationException(
    string code, string message, int statusCode, Exception? innerException = null)
    : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}

public interface IServiceOrderCancellationRepository
{
    Task<ServiceOrderCancellationResult> CancelAsync(
        CancelServiceOrderCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
}

public interface IServiceOrderCancellationCommandHandler
{
    Task<ServiceOrderCancellationResult> HandleAsync(
        CancelServiceOrderCommand command,
        CancellationToken cancellationToken = default);
}

public sealed class ServiceOrderCancellationCommandHandler(
    IEmployeeCredentialChallengeValidator employeeValidator,
    IServiceOrderCancellationRepository repository,
    IShopSessionContext shopSession) : IServiceOrderCancellationCommandHandler
{
    public async Task<ServiceOrderCancellationResult> HandleAsync(
        CancelServiceOrderCommand command,
        CancellationToken cancellationToken = default)
    {
        if (command.ServiceOrderId <= 0 || command.IdempotencyKey == Guid.Empty)
            throw new ServiceOrderCancellationException(
                "invalid_request", "The ServiceOrder cancellation request is invalid.", 400);
        if (command.EmployeeCredentials is null ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            throw new ServiceOrderCancellationException(
                "invalid_employee_credentials", "Fresh manager or admin credentials are required.", 401);
        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new ServiceOrderCancellationException(
                "shop_session_required", "An active ShopSession is required.", 401);

        ValidatedEmployee actor;
        try
        {
            actor = await employeeValidator.ValidateAsync(
                command.EmployeeCredentials,
                shopSession.CompanyId,
                EmployeeProtectedOperation.ServiceOrderCancel,
                cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new ServiceOrderCancellationException(
                exception.Code, exception.Message, exception.StatusCode, exception);
        }

        if (actor.Profile.Trim().ToUpperInvariant() is not ("MANAGER" or "ADMIN"))
            throw new ServiceOrderCancellationException(
                "employee_permission_denied", "Only a MANAGER or ADMIN may cancel a ServiceOrder.", 403);

        return await repository.CancelAsync(command, actor, cancellationToken);
    }
}

public static class ServiceOrderCancellationPermission
{
    public static bool IsAllowedProfile(string? profile) =>
        profile?.Trim().ToUpperInvariant() is "MANAGER" or "ADMIN";
}
