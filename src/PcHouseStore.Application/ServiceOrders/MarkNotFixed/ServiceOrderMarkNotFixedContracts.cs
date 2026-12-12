using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.Application.ServiceOrders.MarkNotFixed;

public sealed record MarkServiceOrderNotFixedCommand(
    long ServiceOrderId,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record ServiceOrderMarkedNotFixedDto(
    string Id,
    string Status,
    string TechnicalOutcome,
    DateTime MarkedNotFixedAtUtc,
    string EmployeeName);

public sealed record ServiceOrderMarkNotFixedResult(int StatusCode, ServiceOrderMarkedNotFixedDto Resource);
public sealed record ServiceOrderMarkNotFixedValidationError(string Field, string Code, string Message);

public sealed class ServiceOrderMarkNotFixedException(
    string code,
    string message,
    int statusCode,
    IReadOnlyList<ServiceOrderMarkNotFixedValidationError>? errors = null,
    Exception? innerException = null)
    : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
    public IReadOnlyList<ServiceOrderMarkNotFixedValidationError> Errors { get; } = errors ?? [];
}

public interface IServiceOrderMarkNotFixedRepository
{
    Task<ServiceOrderMarkNotFixedResult> MarkNotFixedAsync(
        MarkServiceOrderNotFixedCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
}

public interface IServiceOrderMarkNotFixedCommandHandler
{
    Task<ServiceOrderMarkNotFixedResult> HandleAsync(
        MarkServiceOrderNotFixedCommand command,
        CancellationToken cancellationToken = default);
}

public sealed class MarkServiceOrderNotFixedCommandHandler(
    IEmployeeCredentialChallengeValidator employeeValidator,
    IServiceOrderMarkNotFixedRepository repository,
    IShopSessionContext shopSession) : IServiceOrderMarkNotFixedCommandHandler
{
    public async Task<ServiceOrderMarkNotFixedResult> HandleAsync(
        MarkServiceOrderNotFixedCommand command,
        CancellationToken cancellationToken = default)
    {
        var errors = new List<ServiceOrderMarkNotFixedValidationError>();
        if (command.ServiceOrderId <= 0)
            errors.Add(new(nameof(command.ServiceOrderId), "invalid_format", "ServiceOrderId must be a positive identifier."));
        if (command.EmployeeCredentials is null ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            errors.Add(new(nameof(command.EmployeeCredentials), "required", "Fresh employee credentials are required."));
        if (command.IdempotencyKey == Guid.Empty)
            errors.Add(new(nameof(command.IdempotencyKey), "invalid_format", "A non-empty Idempotency-Key is required."));
        if (errors.Count > 0)
            throw new ServiceOrderMarkNotFixedException(
                errors.Any(error => error.Field == nameof(command.EmployeeCredentials)) ? "invalid_employee_credentials" : "invalid_request",
                "The Mark Not Fixed request is invalid.",
                errors.Any(error => error.Field == nameof(command.EmployeeCredentials)) ? 401 : 400,
                errors);

        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new ServiceOrderMarkNotFixedException("shop_session_required", "An active ShopSession is required.", 401);

        ValidatedEmployee actor;
        try
        {
            actor = await employeeValidator.ValidateAsync(
                command.EmployeeCredentials!,
                shopSession.CompanyId,
                EmployeeProtectedOperation.ServiceOrderMarkNotFixed,
                cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new ServiceOrderMarkNotFixedException(exception.Code, exception.Message, exception.StatusCode);
        }

        return await repository.MarkNotFixedAsync(command, actor, cancellationToken);
    }
}

public static class ServiceOrderMarkNotFixedPermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is
        "EMPLOYEE" or "MANAGER" or "ADMIN";
}
