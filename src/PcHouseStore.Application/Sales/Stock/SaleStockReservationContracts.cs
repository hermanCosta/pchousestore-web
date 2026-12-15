using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.Application.Sales.Stock;

public sealed record ReserveSaleStockCommand(
    long SaleId,
    long SaleItemId,
    int RequestedQuantity,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record ReleaseSaleStockCommand(
    long SaleId,
    long SaleItemId,
    int Quantity,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record SaleStockReservationResult(
    string SaleId,
    string SaleItemId,
    int ReservedQuantity,
    int ActiveReservedQuantity,
    int AvailableQuantity,
    string? ReservationId = null,
    string? ReservationLineId = null,
    int? ReleasedQuantity = null);

public sealed class SaleStockReservationException(
    string code,
    string message,
    int statusCode,
    Exception? innerException = null)
    : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}

public interface ISaleStockReservationRepository
{
    Task<SaleStockReservationResult> ReserveAsync(
        ReserveSaleStockCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);

    Task<SaleStockReservationResult> ReleaseAsync(
        ReleaseSaleStockCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
}

public interface ISaleStockReservationCommandHandler
{
    Task<SaleStockReservationResult> ReserveAsync(
        ReserveSaleStockCommand command,
        CancellationToken cancellationToken = default);

    Task<SaleStockReservationResult> ReleaseAsync(
        ReleaseSaleStockCommand command,
        CancellationToken cancellationToken = default);
}

public sealed class SaleStockReservationCommandHandler(
    IEmployeeCredentialChallengeValidator employeeValidator,
    ISaleStockReservationRepository repository,
    IShopSessionContext shopSession) : ISaleStockReservationCommandHandler
{
    public Task<SaleStockReservationResult> ReserveAsync(
        ReserveSaleStockCommand command,
        CancellationToken cancellationToken = default)
    {
        ValidateCommon(command.SaleId, command.SaleItemId, command.EmployeeCredentials, command.IdempotencyKey);
        if (command.RequestedQuantity <= 0)
            throw InvalidRequest("Requested reservation quantity must be a positive whole number.");
        return ExecuteAsync(command.EmployeeCredentials!,
            actor => repository.ReserveAsync(command, actor, cancellationToken), cancellationToken);
    }

    public Task<SaleStockReservationResult> ReleaseAsync(
        ReleaseSaleStockCommand command,
        CancellationToken cancellationToken = default)
    {
        ValidateCommon(command.SaleId, command.SaleItemId, command.EmployeeCredentials, command.IdempotencyKey);
        if (command.Quantity <= 0)
            throw InvalidRequest("Release quantity must be a positive whole number.");
        return ExecuteAsync(command.EmployeeCredentials!,
            actor => repository.ReleaseAsync(command, actor, cancellationToken), cancellationToken);
    }

    private async Task<SaleStockReservationResult> ExecuteAsync(
        EmployeeCredentialChallenge credentials,
        Func<ValidatedEmployee, Task<SaleStockReservationResult>> action,
        CancellationToken cancellationToken)
    {
        try
        {
            if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
                throw new SaleStockReservationException("shop_session_required",
                    "An active ShopSession is required.", 401);
        }
        catch (UnauthorizedAccessException)
        {
            throw new SaleStockReservationException("shop_session_required",
                "An active ShopSession is required.", 401);
        }

        ValidatedEmployee actor;
        try
        {
            actor = await employeeValidator.ValidateAsync(credentials, shopSession.CompanyId,
                EmployeeProtectedOperation.SaleStock, cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new SaleStockReservationException(exception.Code, exception.Message, exception.StatusCode, exception);
        }

        return await action(actor);
    }

    private static void ValidateCommon(
        long saleId,
        long saleItemId,
        EmployeeCredentialChallenge? credentials,
        Guid idempotencyKey)
    {
        if (saleId <= 0 || saleItemId <= 0)
            throw InvalidRequest("Sale and SaleItem identifiers must be positive.");
        if (credentials is null || string.IsNullOrWhiteSpace(credentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(credentials.Password))
            throw new SaleStockReservationException("invalid_employee_credentials",
                "Fresh employee credentials are required.", 401);
        if (idempotencyKey == Guid.Empty)
            throw InvalidRequest("A non-empty Idempotency-Key is required.");
    }

    private static SaleStockReservationException InvalidRequest(string message) =>
        new("invalid_request", message, 400);
}

public static class SaleStockReservationPermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is
        "EMPLOYEE" or "MANAGER" or "ADMIN";
}
