using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.Application.Stock.Transfers;

public sealed record StockTransferReceiptLineSelection(long StockTransferLineId, int QuantityReceived);
public sealed record StockTransferSerializedReceiptLineSelection(long StockTransferUnitLineId, string? ObservedAssetCode, string? ReceivedCondition);
public sealed record ReceiveStockTransferCommand(long StockTransferId, IReadOnlyList<StockTransferReceiptLineSelection>? Lines, EmployeeCredentialChallenge? EmployeeCredentials, Guid IdempotencyKey, IReadOnlyList<long>? DiscrepancyIdsToResolve = null, IReadOnlyList<StockTransferSerializedReceiptLineSelection>? SerializedLines = null);
public sealed record StockTransferReceivedLineDto(long StockTransferLineId, long ProductCatalogItemId, int QuantityReceived, int QuantityReceivedTotal, int QuantityOutstanding);
public sealed record StockTransferReceivedSerializedLineDto(long StockTransferUnitLineId, long RefurbishedUnitId, string AssetCode, string ReceivedCondition);
public sealed record StockTransferReceivedDto(long Id, string Status, DateTime ReceivedAtUtc, long ReceivedByEmployeeId, string EmployeeNameSnapshot, IReadOnlyList<StockTransferReceivedLineDto> Lines, IReadOnlyList<long>? ResolvedDiscrepancyIds = null, long? ResolvedCorrectiveDiscrepancyId = null, IReadOnlyList<StockTransferReceivedSerializedLineDto>? SerializedLines = null);

public sealed class StockTransferReceiptException(string code, string message, int statusCode, Exception? innerException = null) : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}

public interface IStockTransferReceiptRepository
{
    Task<StockTransferReceivedDto> ReceiveAsync(ReceiveStockTransferCommand command, long companyId, long destinationShopId, ValidatedEmployee actor, CancellationToken cancellationToken = default);
}

public interface IStockTransferReceiptCommandHandler
{
    Task<StockTransferReceivedDto> HandleAsync(ReceiveStockTransferCommand command, CancellationToken cancellationToken = default);
}

public sealed class StockTransferReceiptValidator
{
    public void Validate(ReceiveStockTransferCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.StockTransferId <= 0)
            throw Invalid("A positive StockTransfer identifier is required.");
        if ((command.Lines is null || command.Lines.Count == 0) && (command.SerializedLines is null || command.SerializedLines.Count == 0))
            throw Invalid("At least one quantity-tracked or serialized transfer line is required.");
        if (command.Lines?.Any(line => line.StockTransferLineId <= 0 || line.QuantityReceived <= 0) == true)
            throw Invalid("StockTransfer line identifiers and received quantities must be positive whole numbers.");
        if (command.Lines is not null && command.Lines.Select(line => line.StockTransferLineId).Distinct().Count() != command.Lines.Count)
            throw Invalid("A StockTransfer line may appear only once in a receipt.");
        if (command.SerializedLines?.Any(line => line.StockTransferUnitLineId <= 0 || string.IsNullOrWhiteSpace(line.ObservedAssetCode) || line.ObservedAssetCode.Trim().Length > 160 || line.ReceivedCondition?.Trim().ToUpperInvariant() is not ("AVAILABLE" or "QUARANTINED")) == true)
            throw Invalid("Serialized receipt lines require a positive line ID, observed asset code and valid received condition.");
        if (command.SerializedLines is not null && command.SerializedLines.Select(line => line.StockTransferUnitLineId).Distinct().Count() != command.SerializedLines.Count)
            throw Invalid("A serialized transfer line may appear only once in a receipt.");
        if (command.DiscrepancyIdsToResolve?.Any(id => id <= 0) == true ||
            command.DiscrepancyIdsToResolve?.Distinct().Count() != command.DiscrepancyIdsToResolve?.Count)
            throw Invalid("Discrepancy IDs to resolve must be positive and unique.");
        if (command.EmployeeCredentials is null || string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) || string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            throw new StockTransferReceiptException("invalid_employee_credentials", "Fresh employee credentials are required to receive a StockTransfer.", 401);
        if (command.IdempotencyKey == Guid.Empty)
            throw Invalid("A valid UUID Idempotency-Key header is required.");
    }

    private static StockTransferReceiptException Invalid(string message) => new("invalid_request", message, 400);
}

public sealed class StockTransferReceiptCommandHandler(
    StockTransferReceiptValidator validator,
    IEmployeeCredentialChallengeValidator employeeValidator,
    IStockTransferReceiptRepository repository,
    IShopSessionContext shopSession) : IStockTransferReceiptCommandHandler
{
    public async Task<StockTransferReceivedDto> HandleAsync(ReceiveStockTransferCommand command, CancellationToken cancellationToken = default)
    {
        validator.Validate(command);
        long companyId;
        long destinationShopId;
        try
        {
            companyId = shopSession.CompanyId;
            destinationShopId = shopSession.ShopId;
            if (companyId <= 0 || destinationShopId <= 0)
                throw new UnauthorizedAccessException();
        }
        catch (UnauthorizedAccessException)
        {
            throw new StockTransferReceiptException("shop_session_required", "A valid authenticated ShopSession is required.", 401);
        }

        ValidatedEmployee actor;
        try
        {
            actor = await employeeValidator.ValidateAsync(command.EmployeeCredentials!, companyId, EmployeeProtectedOperation.StockTransferReceive, cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new StockTransferReceiptException(exception.Code, exception.Message, exception.StatusCode, exception);
        }

        return await repository.ReceiveAsync(command, companyId, destinationShopId, actor, cancellationToken);
    }
}

public static class StockTransferReceivePermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is "EMPLOYEE" or "MANAGER" or "ADMIN";
}
