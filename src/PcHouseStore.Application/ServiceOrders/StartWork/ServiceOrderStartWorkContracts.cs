using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.Application.ServiceOrders.StartWork;

public sealed record StartServiceOrderWorkCommand(
    long ServiceOrderId,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record ServiceOrderStatusEmployeeDto(string Id, string Name);

public sealed record ServiceOrderStatusEventDto(string Id, string EventType, DateTime OccurredAt);

public sealed record ServiceOrderStatusNoteDto(string Id, string Text, DateTime CreatedAt);

public sealed record ServiceOrderStatusResponse(
    string Id,
    long DisplayNumber,
    string PreviousStatus,
    string Status,
    string? TechnicalOutcome,
    DateTime UpdatedAt,
    ServiceOrderStatusEmployeeDto UpdatedBy,
    ServiceOrderStatusEventDto Event,
    ServiceOrderStatusNoteDto Note);

public sealed record ServiceOrderStartWorkResult(int StatusCode, ServiceOrderStatusResponse Resource);

public sealed record ServiceOrderStartWorkValidationError(string Field, string Code, string Message);

public sealed class ServiceOrderStartWorkException(
    string code,
    string message,
    int statusCode,
    IReadOnlyList<ServiceOrderStartWorkValidationError>? errors = null,
    Exception? innerException = null)
    : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
    public IReadOnlyList<ServiceOrderStartWorkValidationError> Errors { get; } = errors ?? [];
}

public interface IServiceOrderStartWorkRepository
{
    Task<ServiceOrderStartWorkResult> StartAsync(
        StartServiceOrderWorkCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
}

public interface IServiceOrderStartWorkCommandHandler
{
    Task<ServiceOrderStartWorkResult> HandleAsync(
        StartServiceOrderWorkCommand command,
        CancellationToken cancellationToken = default);
}

public sealed class ServiceOrderStartWorkCommandHandler(
    IEmployeeCredentialChallengeValidator employeeValidator,
    IServiceOrderStartWorkRepository repository,
    IShopSessionContext shopSession) : IServiceOrderStartWorkCommandHandler
{
    public async Task<ServiceOrderStartWorkResult> HandleAsync(
        StartServiceOrderWorkCommand command,
        CancellationToken cancellationToken = default)
    {
        var errors = new List<ServiceOrderStartWorkValidationError>();
        if (command.ServiceOrderId <= 0)
            errors.Add(new(nameof(command.ServiceOrderId), "invalid_format", "ServiceOrderId must be a positive identifier."));
        if (command.EmployeeCredentials is null ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            errors.Add(new(nameof(command.EmployeeCredentials), "required", "Fresh employee credentials are required."));
        if (command.IdempotencyKey == Guid.Empty)
            errors.Add(new(nameof(command.IdempotencyKey), "invalid_format", "A non-empty Idempotency-Key is required."));
        if (errors.Count > 0)
            throw new ServiceOrderStartWorkException(
                errors.Any(error => error.Field == nameof(command.EmployeeCredentials)) ? "invalid_employee_credentials" : "invalid_request",
                "The Start Work request is invalid.",
                errors.Any(error => error.Field == nameof(command.EmployeeCredentials)) ? 401 : 400,
                errors);

        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new ServiceOrderStartWorkException("shop_session_required", "An active ShopSession is required.", 401);

        ValidatedEmployee actor;
        try
        {
            // Credential validation deliberately precedes repository idempotency handling:
            // every attempt, including a replay, must present fresh valid employee credentials.
            actor = await employeeValidator.ValidateAsync(
                command.EmployeeCredentials!,
                shopSession.CompanyId,
                EmployeeProtectedOperation.ServiceOrderStartWork,
                cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new ServiceOrderStartWorkException(exception.Code, exception.Message, exception.StatusCode);
        }

        return await repository.StartAsync(command, actor, cancellationToken);
    }
}
