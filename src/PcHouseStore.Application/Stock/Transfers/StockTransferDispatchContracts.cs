using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.Application.Stock.Transfers;

public sealed record DispatchStockTransferCommand(
    long StockTransferId,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record StockTransferDispatchedLineDto(
    long Id,
    long ProductCatalogItemId,
    int QuantityDispatched);

public sealed record StockTransferDispatchedUnitLineDto(
    long Id,
    long RefurbishedUnitId,
    string AssetCode);

public sealed record StockTransferDispatchedDto(
    long Id,
    string Status,
    DateTime DispatchedAtUtc,
    long DispatchedByEmployeeId,
    string EmployeeNameSnapshot,
    IReadOnlyList<StockTransferDispatchedLineDto> Lines,
    IReadOnlyList<StockTransferDispatchedUnitLineDto>? SerializedUnits = null);

public sealed class StockTransferDispatchException(
    string code, string message, int statusCode, Exception? innerException = null)
    : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}

public interface IStockTransferDispatchRepository
{
    Task<StockTransferDispatchedDto> DispatchAsync(
        DispatchStockTransferCommand command,
        long companyId,
        long sourceShopId,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
}

public interface IStockTransferDispatchCommandHandler
{
    Task<StockTransferDispatchedDto> HandleAsync(
        DispatchStockTransferCommand command,
        CancellationToken cancellationToken = default);
}

public sealed class StockTransferDispatchValidator
{
    public void Validate(DispatchStockTransferCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.StockTransferId <= 0)
            throw Invalid("A positive StockTransfer identifier is required.");
        if (command.EmployeeCredentials is null ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            throw new StockTransferDispatchException(
                "invalid_employee_credentials",
                "Fresh employee credentials are required to dispatch a StockTransfer.",
                401);
        if (command.IdempotencyKey == Guid.Empty)
            throw Invalid("A valid UUID Idempotency-Key header is required.");
    }

    private static StockTransferDispatchException Invalid(string message) =>
        new("invalid_request", message, 400);
}

public sealed class StockTransferDispatchCommandHandler(
    StockTransferDispatchValidator validator,
    IEmployeeCredentialChallengeValidator employeeValidator,
    IStockTransferDispatchRepository repository,
    IShopSessionContext shopSession) : IStockTransferDispatchCommandHandler
{
    public async Task<StockTransferDispatchedDto> HandleAsync(
        DispatchStockTransferCommand command,
        CancellationToken cancellationToken = default)
    {
        validator.Validate(command);

        long companyId;
        long sourceShopId;
        try
        {
            companyId = shopSession.CompanyId;
            sourceShopId = shopSession.ShopId;
            if (companyId <= 0 || sourceShopId <= 0)
                throw new UnauthorizedAccessException();
        }
        catch (UnauthorizedAccessException)
        {
            throw new StockTransferDispatchException(
                "shop_session_required", "A valid ShopSession is required.", 401);
        }

        ValidatedEmployee actor;
        try
        {
            actor = await employeeValidator.ValidateAsync(
                command.EmployeeCredentials!,
                companyId,
                EmployeeProtectedOperation.StockTransferDispatch,
                cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new StockTransferDispatchException(
                exception.Code, exception.Message, exception.StatusCode, exception);
        }

        return await repository.DispatchAsync(
            command, companyId, sourceShopId, actor, cancellationToken);
    }
}

public static class StockTransferDispatchPermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is
        "EMPLOYEE" or "MANAGER" or "ADMIN";
}
