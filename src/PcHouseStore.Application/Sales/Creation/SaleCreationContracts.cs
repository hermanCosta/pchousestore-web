using PcHouseStore.Application.Security;

namespace PcHouseStore.Application.Sales.Creation;

public sealed record SaleCreationLine(long CatalogItemId, int Quantity, long? RefurbishedUnitId = null);

public sealed record CreateSaleCommand(
    long CustomerId,
    IReadOnlyList<SaleCreationLine>? Lines,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record SaleCreatedLine(
    string Id,
    string CatalogueItemId,
    string ItemKind,
    string Description,
    int Quantity,
    decimal UnitPrice,
    decimal LineTotal,
    string? RefurbishedUnitId = null);

public sealed record SaleCreatedDto(
    string Id,
    string Status,
    string CurrencyCode,
    DateTime CreatedAtUtc,
    string CustomerId,
    string CustomerName,
    decimal Total,
    IReadOnlyList<SaleCreatedLine> Lines);

public sealed record SaleCreationResult(int StatusCode, SaleCreatedDto Resource);

public sealed record SaleCreationValidationError(string Field, string Code, string Message);

public sealed class SaleCreationException(
    string code,
    string message,
    int statusCode,
    IReadOnlyList<SaleCreationValidationError>? errors = null,
    Exception? innerException = null)
    : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
    public IReadOnlyList<SaleCreationValidationError> Errors { get; } = errors ?? [];
}

public sealed class RetryableSaleCreationException(Exception innerException)
    : Exception("A transient Sale creation conflict occurred.", innerException);

public interface ISaleCreationValidator
{
    IReadOnlyList<SaleCreationValidationError> Validate(CreateSaleCommand command);
}

public interface ISaleCreationRepository
{
    Task<SaleCreationResult> CreateAsync(
        CreateSaleCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
}

public interface ISaleCreationCommandHandler
{
    Task<SaleCreationResult> HandleAsync(
        CreateSaleCommand command,
        CancellationToken cancellationToken = default);
}
