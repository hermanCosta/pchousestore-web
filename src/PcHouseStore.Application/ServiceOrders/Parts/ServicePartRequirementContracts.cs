using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.Application.ServiceOrders.Parts;

public sealed record CreateServicePartRequirementCommand(
    long ServiceOrderId,
    long ServiceOrderItemId,
    int RequiredQuantity,
    bool BlocksWork,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record UpdateServicePartRequirementCommand(
    long ServiceOrderId,
    long RequirementId,
    int RequiredQuantity,
    bool BlocksWork,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record CancelServicePartRequirementCommand(
    long ServiceOrderId,
    long RequirementId,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record ReserveServicePartCommand(
    long ServiceOrderId,
    long RequirementId,
    int RequestedQuantity,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record ReleaseServicePartReservationCommand(
    long ServiceOrderId,
    long RequirementId,
    int Quantity,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record ConsumeServicePartCommand(
    long ServiceOrderId,
    long RequirementId,
    long ReservationLineId,
    int Quantity,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record ReverseServicePartConsumptionCommand(
    long ServiceOrderId,
    long RequirementId,
    long OriginalConsumptionMovementId,
    int Quantity,
    string Reason,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record ServicePartRequirementResult(
    string RequirementId,
    string Status,
    int RequiredQuantity,
    int CoveredQuantity,
    int UncoveredQuantity,
    int? ReservedQuantity = null,
    int? ReleasedQuantity = null,
    string? ReservationId = null,
    int? ConsumedQuantity = null,
    string? ReservationLineId = null,
    int? ReversedQuantity = null,
    string? OriginalConsumptionMovementId = null,
    string? ReversalMovementId = null);

public sealed record ServicePartRequirementValidationError(string Field, string Code, string Message);

public sealed class ServicePartRequirementException(
    string code,
    string message,
    int statusCode,
    IReadOnlyList<ServicePartRequirementValidationError>? errors = null,
    Exception? innerException = null)
    : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
    public IReadOnlyList<ServicePartRequirementValidationError> Errors { get; } = errors ?? [];
}

public interface IServicePartRequirementRepository
{
    Task<ServicePartRequirementResult> CreateAsync(
        CreateServicePartRequirementCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);

    Task<ServicePartRequirementResult> UpdateAsync(
        UpdateServicePartRequirementCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);

    Task<ServicePartRequirementResult> CancelAsync(
        CancelServicePartRequirementCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);

    Task<ServicePartRequirementResult> ReserveAsync(
        ReserveServicePartCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);

    Task<ServicePartRequirementResult> ReleaseAsync(
        ReleaseServicePartReservationCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);

    Task<ServicePartRequirementResult> ConsumeAsync(
        ConsumeServicePartCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);

    Task<ServicePartRequirementResult> ReverseConsumptionAsync(
        ReverseServicePartConsumptionCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
}

public interface IServicePartRequirementCommandHandler
{
    Task<ServicePartRequirementResult> CreateAsync(
        CreateServicePartRequirementCommand command,
        CancellationToken cancellationToken = default);

    Task<ServicePartRequirementResult> UpdateAsync(
        UpdateServicePartRequirementCommand command,
        CancellationToken cancellationToken = default);

    Task<ServicePartRequirementResult> CancelAsync(
        CancelServicePartRequirementCommand command,
        CancellationToken cancellationToken = default);

    Task<ServicePartRequirementResult> ReserveAsync(
        ReserveServicePartCommand command,
        CancellationToken cancellationToken = default);

    Task<ServicePartRequirementResult> ReleaseAsync(
        ReleaseServicePartReservationCommand command,
        CancellationToken cancellationToken = default);

    Task<ServicePartRequirementResult> ConsumeAsync(
        ConsumeServicePartCommand command,
        CancellationToken cancellationToken = default);

    Task<ServicePartRequirementResult> ReverseConsumptionAsync(
        ReverseServicePartConsumptionCommand command,
        CancellationToken cancellationToken = default);
}

public sealed class ServicePartRequirementCommandHandler(
    IEmployeeCredentialChallengeValidator employeeValidator,
    IServicePartRequirementRepository repository,
    IShopSessionContext shopSession) : IServicePartRequirementCommandHandler
{
    public Task<ServicePartRequirementResult> CreateAsync(
        CreateServicePartRequirementCommand command,
        CancellationToken cancellationToken = default)
    {
        ValidateCommon(command.ServiceOrderId, command.EmployeeCredentials, command.IdempotencyKey);
        if (command.ServiceOrderItemId <= 0 || command.RequiredQuantity <= 0)
            throw InvalidRequest("A valid Product ServiceOrderItem and positive required quantity are required.");
        return ExecuteAsync(command.EmployeeCredentials!, EmployeeProtectedOperation.ServiceOrderPartStock,
            actor => repository.CreateAsync(command, actor, cancellationToken), cancellationToken);
    }

    public Task<ServicePartRequirementResult> UpdateAsync(
        UpdateServicePartRequirementCommand command,
        CancellationToken cancellationToken = default)
    {
        ValidateCommon(command.ServiceOrderId, command.EmployeeCredentials, command.IdempotencyKey);
        if (command.RequirementId <= 0 || command.RequiredQuantity <= 0)
            throw InvalidRequest("A valid requirement and positive required quantity are required.");
        return ExecuteAsync(command.EmployeeCredentials!, EmployeeProtectedOperation.ServiceOrderPartStock,
            actor => repository.UpdateAsync(command, actor, cancellationToken), cancellationToken);
    }

    public Task<ServicePartRequirementResult> CancelAsync(
        CancelServicePartRequirementCommand command,
        CancellationToken cancellationToken = default)
    {
        ValidateCommon(command.ServiceOrderId, command.EmployeeCredentials, command.IdempotencyKey);
        if (command.RequirementId <= 0)
            throw InvalidRequest("A valid requirement is required.");
        return ExecuteAsync(command.EmployeeCredentials!, EmployeeProtectedOperation.ServiceOrderPartStock,
            actor => repository.CancelAsync(command, actor, cancellationToken), cancellationToken);
    }

    public Task<ServicePartRequirementResult> ReserveAsync(
        ReserveServicePartCommand command,
        CancellationToken cancellationToken = default)
    {
        ValidateCommon(command.ServiceOrderId, command.EmployeeCredentials, command.IdempotencyKey);
        if (command.RequirementId <= 0 || command.RequestedQuantity <= 0)
            throw InvalidRequest("A valid requirement and positive requested reservation quantity are required.");
        return ExecuteAsync(command.EmployeeCredentials!, EmployeeProtectedOperation.ServiceOrderPartStock,
            actor => repository.ReserveAsync(command, actor, cancellationToken), cancellationToken);
    }

    public Task<ServicePartRequirementResult> ReleaseAsync(
        ReleaseServicePartReservationCommand command,
        CancellationToken cancellationToken = default)
    {
        ValidateCommon(command.ServiceOrderId, command.EmployeeCredentials, command.IdempotencyKey);
        if (command.RequirementId <= 0 || command.Quantity <= 0)
            throw InvalidRequest("A valid requirement and positive release quantity are required.");
        return ExecuteAsync(command.EmployeeCredentials!, EmployeeProtectedOperation.ServiceOrderPartStock,
            actor => repository.ReleaseAsync(command, actor, cancellationToken), cancellationToken);
    }

    public Task<ServicePartRequirementResult> ConsumeAsync(
        ConsumeServicePartCommand command,
        CancellationToken cancellationToken = default)
    {
        ValidateCommon(command.ServiceOrderId, command.EmployeeCredentials, command.IdempotencyKey);
        if (command.RequirementId <= 0 || command.ReservationLineId <= 0 || command.Quantity <= 0)
            throw InvalidRequest("A valid requirement, reservation line and positive consumed quantity are required.");
        return ExecuteAsync(command.EmployeeCredentials!, EmployeeProtectedOperation.ServiceOrderPartStock,
            actor => repository.ConsumeAsync(command, actor, cancellationToken), cancellationToken);
    }

    public Task<ServicePartRequirementResult> ReverseConsumptionAsync(
        ReverseServicePartConsumptionCommand command,
        CancellationToken cancellationToken = default)
    {
        ValidateCommon(command.ServiceOrderId, command.EmployeeCredentials, command.IdempotencyKey);
        if (command.RequirementId <= 0 || command.OriginalConsumptionMovementId <= 0 || command.Quantity <= 0)
            throw InvalidRequest("A valid requirement, original consumption movement and positive reversal quantity are required.");
        if (string.IsNullOrWhiteSpace(command.Reason) || command.Reason.Trim().Length > 500)
            throw InvalidRequest("A non-empty reversal reason of at most 500 characters is required.");
        return ExecuteAsync(command.EmployeeCredentials!, EmployeeProtectedOperation.ServiceOrderPartStock,
            actor => repository.ReverseConsumptionAsync(command with { Reason = command.Reason.Trim() }, actor, cancellationToken),
            cancellationToken);
    }

    private async Task<ServicePartRequirementResult> ExecuteAsync(
        EmployeeCredentialChallenge credentials,
        EmployeeProtectedOperation operation,
        Func<ValidatedEmployee, Task<ServicePartRequirementResult>> action,
        CancellationToken cancellationToken)
    {
        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new ServicePartRequirementException("shop_session_required", "An active ShopSession is required.", 401);

        ValidatedEmployee actor;
        try
        {
            actor = await employeeValidator.ValidateAsync(credentials, shopSession.CompanyId, operation, cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new ServicePartRequirementException(exception.Code, exception.Message, exception.StatusCode);
        }

        return await action(actor);
    }

    private static void ValidateCommon(
        long serviceOrderId,
        EmployeeCredentialChallenge? credentials,
        Guid idempotencyKey)
    {
        if (serviceOrderId <= 0)
            throw InvalidRequest("ServiceOrderId must be a positive identifier.");
        if (credentials is null || string.IsNullOrWhiteSpace(credentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(credentials.Password))
            throw new ServicePartRequirementException("invalid_employee_credentials", "Fresh employee credentials are required.", 401,
                [new(nameof(credentials), "required", "Fresh employee credentials are required.")]);
        if (idempotencyKey == Guid.Empty)
            throw InvalidRequest("A non-empty Idempotency-Key is required.");
    }

    private static ServicePartRequirementException InvalidRequest(string message) =>
        new("invalid_request", message, 400);
}

public static class ServiceOrderPartStockPermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is
        "EMPLOYEE" or "MANAGER" or "ADMIN";
}
