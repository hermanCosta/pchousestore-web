using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.Application.ServiceOrders.MarkFixed;

public sealed record MarkServiceOrderFixedCommand(
    long ServiceOrderId,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record ServiceOrderMarkedFixedDto(
    string Id,
    string Status,
    string TechnicalOutcome,
    DateTime MarkedFixedAtUtc,
    string EmployeeName);

public sealed record ServiceOrderMarkFixedResult(int StatusCode, ServiceOrderMarkedFixedDto Resource);

public sealed class ServiceOrderMarkFixedException(
    string code,
    string message,
    int statusCode,
    Exception? innerException = null) : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}

public interface IServiceOrderMarkFixedRepository
{
    Task<ServiceOrderMarkFixedResult> MarkFixedAsync(
        MarkServiceOrderFixedCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
}

public interface IServiceOrderMarkFixedCommandHandler
{
    Task<ServiceOrderMarkFixedResult> HandleAsync(
        MarkServiceOrderFixedCommand command,
        CancellationToken cancellationToken = default);
}

public sealed class MarkServiceOrderFixedCommandHandler(
    IEmployeeCredentialChallengeValidator employeeValidator,
    IServiceOrderMarkFixedRepository repository,
    IShopSessionContext shopSession) : IServiceOrderMarkFixedCommandHandler
{
    public async Task<ServiceOrderMarkFixedResult> HandleAsync(
        MarkServiceOrderFixedCommand command,
        CancellationToken cancellationToken = default)
    {
        if (command.ServiceOrderId <= 0 || command.IdempotencyKey == Guid.Empty)
            throw new ServiceOrderMarkFixedException(
                "invalid_request", "The Mark Fixed request is invalid.", 400);
        if (command.EmployeeCredentials is null ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            throw new ServiceOrderMarkFixedException(
                "invalid_employee_credentials", "Fresh employee credentials are required.", 401);
        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new ServiceOrderMarkFixedException(
                "shop_session_required", "An active ShopSession is required.", 401);

        ValidatedEmployee actor;
        try
        {
            actor = await employeeValidator.ValidateAsync(
                command.EmployeeCredentials,
                shopSession.CompanyId,
                EmployeeProtectedOperation.ServiceOrderMarkFixed,
                cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new ServiceOrderMarkFixedException(
                exception.Code, exception.Message, exception.StatusCode);
        }

        return await repository.MarkFixedAsync(command, actor, cancellationToken);
    }
}

public static class ServiceOrderMarkFixedPermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is
        "EMPLOYEE" or "MANAGER" or "ADMIN";
}

