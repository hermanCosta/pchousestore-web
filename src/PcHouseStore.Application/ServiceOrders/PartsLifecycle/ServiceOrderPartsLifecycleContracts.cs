using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.Application.ServiceOrders.PartsLifecycle;

public sealed record ChangeServiceOrderPartsLifecycleCommand(
    long ServiceOrderId,
    string TargetStatus,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record ServiceOrderPartsLifecycleResponse(
    string Id,
    long DisplayNumber,
    string PreviousStatus,
    string Status,
    DateTime UpdatedAt,
    string EmployeeName,
    string EventType,
    string Note);

public sealed class ServiceOrderPartsLifecycleException(string code, string message, int statusCode, Exception? innerException = null)
    : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}

public interface IServiceOrderPartsLifecycleRepository
{
    Task<ServiceOrderPartsLifecycleResponse> ChangeAsync(
        ChangeServiceOrderPartsLifecycleCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
}

public interface IServiceOrderPartsLifecycleCommandHandler
{
    Task<ServiceOrderPartsLifecycleResponse> HandleAsync(
        ChangeServiceOrderPartsLifecycleCommand command,
        CancellationToken cancellationToken = default);
}

public sealed class ServiceOrderPartsLifecycleCommandHandler(
    IEmployeeCredentialChallengeValidator employeeValidator,
    IServiceOrderPartsLifecycleRepository repository,
    IShopSessionContext shopSession) : IServiceOrderPartsLifecycleCommandHandler
{
    public async Task<ServiceOrderPartsLifecycleResponse> HandleAsync(
        ChangeServiceOrderPartsLifecycleCommand command,
        CancellationToken cancellationToken = default)
    {
        if (command.ServiceOrderId <= 0 || command.IdempotencyKey == Guid.Empty ||
            command.TargetStatus is not ("AWAITING_PARTS" or "IN_PROGRESS"))
            throw new ServiceOrderPartsLifecycleException("invalid_request", "The ServiceOrder lifecycle request is invalid.", 400);
        if (command.EmployeeCredentials is null ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            throw new ServiceOrderPartsLifecycleException("invalid_employee_credentials", "Fresh employee credentials are required.", 401);
        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new ServiceOrderPartsLifecycleException("shop_session_required", "An active ShopSession is required.", 401);

        var operation = command.TargetStatus == "AWAITING_PARTS"
            ? EmployeeProtectedOperation.ServiceOrderAwaitingParts
            : EmployeeProtectedOperation.ServiceOrderResume;
        ValidatedEmployee actor;
        try
        {
            actor = await employeeValidator.ValidateAsync(command.EmployeeCredentials, shopSession.CompanyId, operation, cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new ServiceOrderPartsLifecycleException(exception.Code, exception.Message, exception.StatusCode);
        }
        return await repository.ChangeAsync(command, actor, cancellationToken);
    }
}
