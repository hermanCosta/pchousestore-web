using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.Application.Sales.Cancellation;

public sealed class SaleCancellationValidator
{
    public IReadOnlyList<SaleCancellationValidationError> Validate(CancelSaleCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var errors = new List<SaleCancellationValidationError>();

        if (command.SaleId <= 0)
            errors.Add(new("SaleId", "invalid_sale_id", "A valid Sale id is required."));
        if (string.IsNullOrWhiteSpace(command.Reason) ||
            command.Reason.Trim().Length is < 3 or > 500)
            errors.Add(new("reason", "invalid_cancellation_reason",
                "A cancellation reason between 3 and 500 characters is required."));
        if (command.EmployeeCredentials is null ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            errors.Add(new("EmployeeCredentials", "employee_credentials_required",
                "Fresh employee credentials are required to cancel this Sale."));
        if (command.IdempotencyKey == Guid.Empty)
            errors.Add(new("Idempotency-Key", "idempotency_key_required",
                "A valid UUID Idempotency-Key header is required."));

        return errors;
    }
}

public sealed class SaleCancellationCommandHandler(
    SaleCancellationValidator validator,
    IEmployeeCredentialChallengeValidator employeeValidator,
    ISaleCancellationRepository repository,
    IShopSessionContext shopSession) : ISaleCancellationCommandHandler
{
    public async Task<SaleCancellationDto> HandleAsync(
        CancelSaleCommand command,
        CancellationToken cancellationToken = default)
    {
        var errors = validator.Validate(command);
        if (errors.Count > 0)
            throw new SaleCancellationException(
                "invalid_request", "The Sale cancellation request is invalid.", 400, errors);

        ValidatedEmployee employee;
        try
        {
            employee = await employeeValidator.ValidateAsync(
                command.EmployeeCredentials!,
                shopSession.CompanyId,
                EmployeeProtectedOperation.SaleCancellation,
                cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new SaleCancellationException(
                exception.Code, exception.Message, exception.StatusCode, innerException: exception);
        }

        return await repository.CancelAsync(command, employee, cancellationToken);
    }
}
