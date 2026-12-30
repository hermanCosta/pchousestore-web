using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.Application.Stock.Transfers;

public sealed record StockTransferLineSelection(long ProductCatalogItemId, int Quantity);

public sealed record StockTransferSerializedUnitSelection(long RefurbishedUnitId);

public sealed record CreateStockTransferCommand(
    long DestinationShopId,
    IReadOnlyList<StockTransferLineSelection>? Lines,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey,
    long? CorrectsDiscrepancyId = null,
    IReadOnlyList<StockTransferSerializedUnitSelection>? SerializedUnits = null);

public sealed record StockTransferCreatedLineDto(
    long Id,
    long ProductCatalogItemId,
    int QuantityRequested);

public sealed record StockTransferCreatedSerializedUnitDto(
    long Id,
    long RefurbishedUnitId);

public sealed record StockTransferCreatedDto(
    long Id,
    long SourceShopId,
    long DestinationShopId,
    string Status,
    DateTime CreatedAtUtc,
    long CreatedByEmployeeId,
    string EmployeeNameSnapshot,
    IReadOnlyList<StockTransferCreatedLineDto> Lines,
    long? CorrectsDiscrepancyId = null,
    IReadOnlyList<StockTransferCreatedSerializedUnitDto>? SerializedUnits = null);

public sealed class StockTransferCreationException(
    string code, string message, int statusCode, Exception? innerException = null)
    : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}

public interface IStockTransferCreationRepository
{
    Task<StockTransferCreatedDto> CreateAsync(
        CreateStockTransferCommand command,
        long companyId,
        long sourceShopId,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
}

public interface IStockTransferCreationCommandHandler
{
    Task<StockTransferCreatedDto> HandleAsync(
        CreateStockTransferCommand command,
        CancellationToken cancellationToken = default);
}

public sealed class StockTransferCreationValidator
{
    public void Validate(CreateStockTransferCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.DestinationShopId <= 0)
            throw Invalid("A positive destination Shop identifier is required.");
        if (command.CorrectsDiscrepancyId is <= 0)
            throw Invalid("CorrectsDiscrepancyId must be positive when supplied.");
        var lines = command.Lines ?? Array.Empty<StockTransferLineSelection>();
        var serializedUnits = command.SerializedUnits ?? Array.Empty<StockTransferSerializedUnitSelection>();
        if (lines.Count == 0 && serializedUnits.Count == 0)
            throw Invalid("At least one quantity-tracked Product line or serialized unit is required.");
        if (command.CorrectsDiscrepancyId is not null && (lines.Count != 1 || serializedUnits.Count != 0))
            throw Invalid("A corrective StockTransfer must contain exactly one quantity-tracked Product line.");
        if (lines.Any(line => line is null || line.ProductCatalogItemId <= 0 || line.Quantity <= 0))
            throw Invalid("Product identifiers and requested quantities must be positive whole numbers.");
        if (lines.Select(line => line.ProductCatalogItemId).Distinct().Count() != lines.Count)
            throw Invalid("A Product may appear only once in a StockTransfer.");
        if (serializedUnits.Any(unit => unit is null || unit.RefurbishedUnitId <= 0))
            throw Invalid("Serialized unit identifiers must be positive.");
        if (serializedUnits.Select(unit => unit.RefurbishedUnitId).Distinct().Count() != serializedUnits.Count)
            throw Invalid("A serialized unit may appear only once in a StockTransfer.");
        if (command.EmployeeCredentials is null ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            throw new StockTransferCreationException("invalid_employee_credentials",
                "Fresh employee credentials are required to create a StockTransfer.", 401);
        if (command.IdempotencyKey == Guid.Empty)
            throw Invalid("A valid UUID Idempotency-Key header is required.");
    }

    private static StockTransferCreationException Invalid(string message) =>
        new("invalid_request", message, 400);
}

public sealed class StockTransferCreationCommandHandler(
    StockTransferCreationValidator validator,
    IEmployeeCredentialChallengeValidator employeeValidator,
    IStockTransferCreationRepository repository,
    IShopSessionContext shopSession) : IStockTransferCreationCommandHandler
{
    public async Task<StockTransferCreatedDto> HandleAsync(
        CreateStockTransferCommand command, CancellationToken cancellationToken = default)
    {
        validator.Validate(command);
        long companyId;
        long sourceShopId;
        try
        {
            companyId = shopSession.CompanyId;
            sourceShopId = shopSession.ShopId;
            if (companyId <= 0 || sourceShopId <= 0 || sourceShopId == command.DestinationShopId)
                throw new UnauthorizedAccessException();
        }
        catch (UnauthorizedAccessException)
        {
            throw new StockTransferCreationException("shop_session_required",
                "A valid ShopSession and a different destination Shop are required.", 401);
        }

        ValidatedEmployee actor;
        try
        {
            actor = await employeeValidator.ValidateAsync(command.EmployeeCredentials!, companyId,
                EmployeeProtectedOperation.StockTransferCreate, cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new StockTransferCreationException(exception.Code, exception.Message,
                exception.StatusCode, exception);
        }

        return await repository.CreateAsync(command, companyId, sourceShopId, actor, cancellationToken);
    }
}

public static class StockTransferCreatePermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is
        "EMPLOYEE" or "MANAGER" or "ADMIN";
}
