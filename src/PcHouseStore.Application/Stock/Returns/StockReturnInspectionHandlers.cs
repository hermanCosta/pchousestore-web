using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.Application.Stock.Returns;

public sealed class StockReturnInspectionValidator
{
    public void Validate(InspectStockReturnLineCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.StockReturnId <= 0 || command.StockReturnLineId <= 0)
            throw new StockReturnInspectionException("invalid_request",
                "StockReturn and StockReturnLine identifiers must be positive.", 400);
        if (command.Disposition?.Trim().ToUpperInvariant() is not ("RESTOCK" or "QUARANTINE" or "DISPOSE"))
            throw new StockReturnInspectionException("invalid_disposition",
                "Disposition must be RESTOCK, QUARANTINE or DISPOSE.", 400);
        if (command.EmployeeCredentials is null ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            throw new StockReturnInspectionException("invalid_employee_credentials",
                "Fresh employee credentials are required to inspect returned stock.", 401);
        if (command.IdempotencyKey == Guid.Empty)
            throw new StockReturnInspectionException("invalid_request",
                "A valid UUID Idempotency-Key header is required.", 400);
    }
}

public sealed class StockReturnInspectionCommandHandler(
    StockReturnInspectionValidator validator,
    IEmployeeCredentialChallengeValidator employeeValidator,
    IStockReturnInspectionRepository repository,
    IShopSessionContext shopSession) : IStockReturnInspectionCommandHandler
{
    public async Task<StockReturnLineInspectionDto> HandleAsync(
        InspectStockReturnLineCommand command, CancellationToken cancellationToken = default)
    {
        validator.Validate(command);
        long companyId;
        try
        {
            companyId = shopSession.CompanyId;
            if (companyId <= 0 || shopSession.ShopId <= 0) throw new UnauthorizedAccessException();
        }
        catch (UnauthorizedAccessException)
        {
            throw new StockReturnInspectionException("shop_session_required",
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
            throw new StockReturnInspectionException(exception.Code, exception.Message,
                exception.StatusCode, exception);
        }

        return await repository.InspectAsync(command, actor, cancellationToken);
    }
}
