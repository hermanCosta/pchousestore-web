using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.Application.Sales.Delivery;

public sealed class SaleDeliveryValidator
{
    public IReadOnlyList<SaleDeliveryValidationError> Validate(RecordSaleDeliveryCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var errors = new List<SaleDeliveryValidationError>();

        if (command.SaleId <= 0)
            errors.Add(new("SaleId", "invalid_sale_id", "A valid Sale id is required."));
        if (command.EmployeeCredentials is null ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            errors.Add(new("EmployeeCredentials", "employee_credentials_required",
                "Fresh employee credentials are required to confirm delivery."));
        if (command.IdempotencyKey == Guid.Empty)
            errors.Add(new("Idempotency-Key", "idempotency_key_required",
                "A valid UUID Idempotency-Key header is required."));

        return errors;
    }
}

public sealed class SaleDeliveryCommandHandler(
    SaleDeliveryValidator validator,
    IEmployeeCredentialChallengeValidator employeeValidator,
    ISaleDeliveryRepository repository,
    IShopSessionContext shopSession) : ISaleDeliveryCommandHandler
{
    public async Task<SaleDeliveryDto> HandleAsync(
        RecordSaleDeliveryCommand command,
        CancellationToken cancellationToken = default)
    {
        var errors = validator.Validate(command);
        if (errors.Count > 0)
            throw new SaleDeliveryException("invalid_request",
                "The Sale delivery request is invalid.", 400, errors);

        ValidatedEmployee employee;
        try
        {
            employee = await employeeValidator.ValidateAsync(
                command.EmployeeCredentials!,
                shopSession.CompanyId,
                EmployeeProtectedOperation.SaleDelivery,
                cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new SaleDeliveryException(
                exception.Code, exception.Message, exception.StatusCode, innerException: exception);
        }

        return await repository.DeliverAsync(command, employee, cancellationToken);
    }
}
