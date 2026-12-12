using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.Application.ServiceOrders.Diagnosis;

public sealed record RecordServiceOrderDiagnosisCommand(
    long ServiceOrderId,
    EmployeeCredentialChallenge? EmployeeCredentials,
    string? Description,
    Guid IdempotencyKey);

public sealed record ServiceOrderDiagnosisEmployeeDto(string Id, string Name);
public sealed record ServiceOrderDiagnosisNoteDto(string Id, string Description, DateTime CreatedAt);
public sealed record ServiceOrderDiagnosisDto(
    string Id,
    string ServiceOrderId,
    string EventType,
    string Description,
    DateTime CreatedAt,
    ServiceOrderDiagnosisEmployeeDto CreatedBy,
    ServiceOrderDiagnosisNoteDto Note);

public sealed record ServiceOrderDiagnosisResult(int StatusCode, ServiceOrderDiagnosisDto Resource);
public sealed record ServiceOrderDiagnosisValidationError(string Field, string Code, string Message);

public sealed class ServiceOrderDiagnosisException(
    string code,
    string message,
    int statusCode,
    IReadOnlyList<ServiceOrderDiagnosisValidationError>? errors = null,
    Exception? innerException = null)
    : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
    public IReadOnlyList<ServiceOrderDiagnosisValidationError> Errors { get; } = errors ?? [];
}

public interface IServiceOrderDiagnosisRepository
{
    Task<ServiceOrderDiagnosisResult> RecordAsync(
        RecordServiceOrderDiagnosisCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
}

public interface IServiceOrderDiagnosisCommandHandler
{
    Task<ServiceOrderDiagnosisResult> HandleAsync(
        RecordServiceOrderDiagnosisCommand command,
        CancellationToken cancellationToken = default);
}

public sealed class ServiceOrderDiagnosisCommandHandler(
    IEmployeeCredentialChallengeValidator employeeValidator,
    IServiceOrderDiagnosisRepository repository,
    IShopSessionContext shopSession) : IServiceOrderDiagnosisCommandHandler
{
    public async Task<ServiceOrderDiagnosisResult> HandleAsync(
        RecordServiceOrderDiagnosisCommand command,
        CancellationToken cancellationToken = default)
    {
        var errors = new List<ServiceOrderDiagnosisValidationError>();
        if (command.ServiceOrderId <= 0)
            errors.Add(new(nameof(command.ServiceOrderId), "invalid_format", "ServiceOrderId must be a positive identifier."));
        if (command.EmployeeCredentials is null ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            errors.Add(new(nameof(command.EmployeeCredentials), "required", "Fresh employee credentials are required."));
        var description = command.Description?.Trim();
        if (string.IsNullOrWhiteSpace(description))
            errors.Add(new(nameof(command.Description), "required", "Diagnosis description is required."));
        else if (description.Length > 5000)
            errors.Add(new(nameof(command.Description), "maximum_length", "Diagnosis description cannot exceed 5,000 characters."));
        if (command.IdempotencyKey == Guid.Empty)
            errors.Add(new(nameof(command.IdempotencyKey), "invalid_format", "A non-empty Idempotency-Key is required."));
        if (errors.Count > 0)
        {
            var hasCredentialError = errors.Any(error => error.Field == nameof(command.EmployeeCredentials));
            throw new ServiceOrderDiagnosisException(
                hasCredentialError ? "invalid_employee_credentials" : "invalid_request",
                "The Register Diagnosis request is invalid.",
                hasCredentialError ? 401 : errors.Any(error => error.Field == nameof(command.Description)) ? 422 : 400,
                errors);
        }

        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new ServiceOrderDiagnosisException("shop_session_required", "An active ShopSession is required.", 401);

        ValidatedEmployee actor;
        try
        {
            actor = await employeeValidator.ValidateAsync(
                command.EmployeeCredentials!,
                shopSession.CompanyId,
                EmployeeProtectedOperation.ServiceOrderDiagnosis,
                cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new ServiceOrderDiagnosisException(exception.Code, exception.Message, exception.StatusCode);
        }

        return await repository.RecordAsync(command with { Description = description }, actor, cancellationToken);
    }
}
