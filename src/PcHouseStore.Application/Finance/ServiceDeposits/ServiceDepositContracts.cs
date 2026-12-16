using PcHouseStore.Application.Security;

namespace PcHouseStore.Application.Finance.ServiceDeposits;

public sealed record CreateServiceDepositCommand(
    long ServiceOrderId,
    string Purpose,
    decimal TargetAmount,
    string TermsSnapshot,
    string? Notes,
    DateTime? ValidUntil,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record ServiceDepositDto(
    string Id,
    string ServiceOrderId,
    string Purpose,
    decimal TargetAmount,
    decimal AvailableHeld,
    string CurrencyCode,
    string Status,
    string TermsSnapshot,
    string? Notes,
    DateTime? ValidUntil,
    long OriginShopId,
    long ShopId,
    DateTime CreatedAtUtc,
    long CreatedByEmployeeId,
    string CreatedByEmployeeNameSnapshot);

public sealed record ServiceDepositValidationError(string Field, string Code, string Message);

public sealed class ServiceDepositException(
    string code,
    string message,
    int statusCode,
    IReadOnlyList<ServiceDepositValidationError>? errors = null,
    Exception? innerException = null) : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
    public IReadOnlyList<ServiceDepositValidationError> Errors { get; } =
        errors ?? Array.Empty<ServiceDepositValidationError>();
}

public interface IServiceDepositRepository
{
    Task<ServiceDepositDto> CreateAsync(
        CreateServiceDepositCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
}

public interface IServiceDepositCommandHandler
{
    Task<ServiceDepositDto> CreateAsync(
        CreateServiceDepositCommand command,
        CancellationToken cancellationToken = default);
}
