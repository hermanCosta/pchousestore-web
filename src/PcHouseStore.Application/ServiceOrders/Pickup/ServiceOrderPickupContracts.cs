using PcHouseStore.Application.ServiceOrders.Creation;
using PcHouseStore.Application.Security;

namespace PcHouseStore.Application.ServiceOrders.Pickup;

public sealed record ServiceOrderPickupPartUsage(long ReservationLineId, int UsedQuantity);

public sealed record PickUpServiceOrderCommand(
    long ServiceOrderId,
    IReadOnlyList<ServiceOrderPickupPartUsage> PartUsage,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record ServiceOrderPickupPartResult(
    long ReservationLineId,
    int PreviouslyActiveQuantity,
    int UsedQuantity,
    int ReleasedQuantity);

public sealed record ServiceOrderPickupResponse(
    string ServiceOrderId,
    long DisplayNumber,
    string PreviousStatus,
    string Status,
    string? TechnicalOutcome,
    DateTime PickedAtUtc,
    string EmployeeName,
    IReadOnlyList<ServiceOrderPickupPartResult> Parts);

public sealed class ServiceOrderPickupException(
    string code,
    string message,
    int statusCode,
    Exception? innerException = null) : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}

public interface IServiceOrderPickupRepository
{
    Task<ServiceOrderPickupResponse> PickUpAsync(
        PickUpServiceOrderCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
}

public interface IServiceOrderPickupCommandHandler
{
    Task<ServiceOrderPickupResponse> HandleAsync(
        PickUpServiceOrderCommand command,
        CancellationToken cancellationToken = default);
}

public sealed class ServiceOrderPickupCommandHandler(
    IEmployeeCredentialChallengeValidator employeeValidator,
    IServiceOrderPickupRepository repository,
    IShopSessionContext shopSession) : IServiceOrderPickupCommandHandler
{
    public async Task<ServiceOrderPickupResponse> HandleAsync(
        PickUpServiceOrderCommand command,
        CancellationToken cancellationToken = default)
    {
        if (command.ServiceOrderId <= 0 || command.IdempotencyKey == Guid.Empty ||
            command.PartUsage is null ||
            command.PartUsage.Any(x => x.ReservationLineId <= 0 || x.UsedQuantity < 0) ||
            command.PartUsage.Select(x => x.ReservationLineId).Distinct().Count() != command.PartUsage.Count)
            throw new ServiceOrderPickupException("invalid_request", "The ServiceOrder Pickup request is invalid.", 400);

        if (command.EmployeeCredentials is null ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            throw new ServiceOrderPickupException("invalid_employee_credentials", "Fresh employee credentials are required.", 401);

        long companyId;
        try
        {
            companyId = shopSession.CompanyId;
            if (companyId <= 0 || shopSession.ShopId <= 0)
                throw new ServiceOrderPickupException("shop_session_required", "An active ShopSession is required.", 401);
        }
        catch (UnauthorizedAccessException)
        {
            throw new ServiceOrderPickupException("shop_session_required", "An active ShopSession is required.", 401);
        }

        ValidatedEmployee actor;
        try
        {
            actor = await employeeValidator.ValidateAsync(
                command.EmployeeCredentials,
                companyId,
                EmployeeProtectedOperation.ServiceOrderPickup,
                cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new ServiceOrderPickupException(exception.Code, exception.Message, exception.StatusCode);
        }
        catch (UnauthorizedAccessException)
        {
            throw new ServiceOrderPickupException("shop_session_required", "An active ShopSession is required.", 401);
        }

        return await repository.PickUpAsync(command, actor, cancellationToken);
    }
}


public sealed record ServiceOrderPickupReservationPreview(
    string ReservationLineId,
    string ProductName,
    int RemainingActiveReservedQuantity);

public sealed record ServiceOrderPickupPreview(
    string ServiceOrderId,
    long DisplayNumber,
    string Status,
    string TechnicalOutcome,
    string CustomerName,
    string DeviceBrand,
    string DeviceModel,
    string DeviceSerialNumber,
    decimal BalanceDue,
    IReadOnlyList<ServiceOrderPickupReservationPreview> ActiveReservations);

public interface IServiceOrderPickupPreviewRepository
{
    Task<ServiceOrderPickupPreview> GetPreviewAsync(
        long serviceOrderId,
        long companyId,
        long shopId,
        CancellationToken cancellationToken = default);
}

public interface IServiceOrderPickupPreviewQueryHandler
{
    Task<ServiceOrderPickupPreview> HandleAsync(
        long serviceOrderId,
        CancellationToken cancellationToken = default);
}

public sealed class ServiceOrderPickupPreviewQueryHandler(
    IServiceOrderPickupPreviewRepository repository,
    IShopSessionContext shopSession) : IServiceOrderPickupPreviewQueryHandler
{
    public Task<ServiceOrderPickupPreview> HandleAsync(
        long serviceOrderId,
        CancellationToken cancellationToken = default)
    {
        if (serviceOrderId <= 0)
            throw new ServiceOrderPickupException("invalid_request", "ServiceOrderId must be a positive identifier.", 400);
        try
        {
            var companyId = shopSession.CompanyId;
            var shopId = shopSession.ShopId;
            if (companyId <= 0 || shopId <= 0)
                throw new ServiceOrderPickupException("shop_session_required", "An active ShopSession is required.", 401);
            return repository.GetPreviewAsync(serviceOrderId, companyId, shopId, cancellationToken);
        }
        catch (UnauthorizedAccessException)
        {
            throw new ServiceOrderPickupException("shop_session_required", "An active ShopSession is required.", 401);
        }
    }
}

public static class ServiceOrderPickupPermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is
        "EMPLOYEE" or "MANAGER" or "ADMIN";
}
