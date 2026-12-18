using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.Application.Stock.Returns;

public sealed record StockReturnLineSelection(long SourceItemId, int Quantity);

public sealed record CreateStockReturnCommand(
    long? SaleId,
    long? ServiceOrderId,
    long? RefundPaymentTransactionId,
    IReadOnlyList<StockReturnLineSelection>? Lines,
    string? Notes,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record StockReturnCreatedLineDto(
    string Id,
    string SourceItemId,
    string ProductCatalogItemId,
    int QuantityReceived,
    string InspectionStatus);

public sealed record StockReturnCreatedDto(
    string Id,
    string? SaleId,
    string? ServiceOrderId,
    string? RefundPaymentTransactionId,
    string Status,
    DateTime ReturnedAtUtc,
    long ReturnedByEmployeeId,
    string EmployeeNameSnapshot,
    IReadOnlyList<StockReturnCreatedLineDto> Lines);

public sealed class StockReturnCreationException(
    string code, string message, int statusCode, Exception? innerException = null)
    : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}

public interface IStockReturnCreationRepository
{
    Task<StockReturnCreatedDto> CreateAsync(
        CreateStockReturnCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
}

public interface IStockReturnCreationCommandHandler
{
    Task<StockReturnCreatedDto> HandleAsync(
        CreateStockReturnCommand command,
        CancellationToken cancellationToken = default);
}

public sealed class StockReturnCreationValidator
{
    public void Validate(CreateStockReturnCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if ((command.SaleId is null) == (command.ServiceOrderId is null) ||
            command.SaleId is <= 0 || command.ServiceOrderId is <= 0 ||
            command.RefundPaymentTransactionId is <= 0)
            throw Invalid("Exactly one positive SaleId or ServiceOrderId is required; optional identifiers must be positive.");
        if (command.Lines is null || command.Lines.Count == 0)
            throw Invalid("At least one returned Product line must be selected.");
        if (command.Lines.Any(line => line.SourceItemId <= 0 || line.Quantity <= 0))
            throw Invalid("Source item identifiers and return quantities must be positive whole numbers.");
        if (command.Lines.Select(line => line.SourceItemId).Distinct().Count() != command.Lines.Count)
            throw Invalid("A source item may appear only once in a StockReturn.");
        if (command.Notes is not null &&
            (string.IsNullOrWhiteSpace(command.Notes) || command.Notes.Length > 4000))
            throw Invalid("Notes must be non-empty when supplied and cannot exceed 4000 characters.");
        if (command.EmployeeCredentials is null ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            throw new StockReturnCreationException("invalid_employee_credentials",
                "Fresh employee credentials are required to register returned stock.", 401);
        if (command.IdempotencyKey == Guid.Empty)
            throw Invalid("A valid UUID Idempotency-Key header is required.");
    }

    private static StockReturnCreationException Invalid(string message) =>
        new("invalid_request", message, 400);
}

public sealed class StockReturnCreationCommandHandler(
    StockReturnCreationValidator validator,
    IEmployeeCredentialChallengeValidator employeeValidator,
    IStockReturnCreationRepository repository,
    IShopSessionContext shopSession) : IStockReturnCreationCommandHandler
{
    public async Task<StockReturnCreatedDto> HandleAsync(
        CreateStockReturnCommand command, CancellationToken cancellationToken = default)
    {
        validator.Validate(command);
        long companyId;
        try
        {
            companyId = shopSession.CompanyId;
            if (companyId <= 0 || shopSession.ShopId <= 0)
                throw new UnauthorizedAccessException();
        }
        catch (UnauthorizedAccessException)
        {
            throw new StockReturnCreationException("shop_session_required",
                "An active ShopSession is required.", 401);
        }

        ValidatedEmployee actor;
        try
        {
            actor = await employeeValidator.ValidateAsync(command.EmployeeCredentials!, companyId,
                EmployeeProtectedOperation.SaleStock, cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new StockReturnCreationException(exception.Code, exception.Message,
                exception.StatusCode, exception);
        }

        return await repository.CreateAsync(command, actor, cancellationToken);
    }
}
