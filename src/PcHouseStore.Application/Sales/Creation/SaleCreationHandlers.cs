using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.Application.Sales.Creation;

public sealed class SaleCreationValidator : ISaleCreationValidator
{
    public IReadOnlyList<SaleCreationValidationError> Validate(CreateSaleCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var errors = new List<SaleCreationValidationError>();

        if (command.CustomerId <= 0)
            errors.Add(new(nameof(command.CustomerId), "must_be_positive", "CustomerId must be positive."));

        if (command.Lines is null || command.Lines.Count == 0)
            errors.Add(new(nameof(command.Lines), "at_least_one_required", "At least one Sale line is required."));
        else
        {
            for (var index = 0; index < command.Lines.Count; index++)
            {
                var line = command.Lines[index];
                if (line.CatalogItemId <= 0)
                    errors.Add(new($"lines[{index}].catalogueItemId", "must_be_positive", "Catalogue item identifier must be positive."));
                if (line.Quantity <= 0)
                    errors.Add(new($"lines[{index}].quantity", "must_be_positive", "Quantity must be a positive whole number."));
                if (line.RefurbishedUnitId is <= 0)
                    errors.Add(new($"lines[{index}].refurbishedUnitId", "must_be_positive", "Refurbished unit identifier must be positive when supplied."));
            }
        }

        if (command.EmployeeCredentials is null ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            errors.Add(new(nameof(command.EmployeeCredentials), "required", "Fresh employee credentials are required."));

        if (command.IdempotencyKey == Guid.Empty)
            errors.Add(new("Idempotency-Key", "required", "A valid UUID Idempotency-Key is required."));

        return errors;
    }
}

public sealed class SaleCreationCommandHandler(
    ISaleCreationValidator validator,
    IEmployeeCredentialChallengeValidator employeeValidator,
    ISaleCreationRepository repository,
    IShopSessionContext shopSession) : ISaleCreationCommandHandler
{
    public async Task<SaleCreationResult> HandleAsync(
        CreateSaleCommand command,
        CancellationToken cancellationToken = default)
    {
        var errors = validator.Validate(command);
        if (errors.Count > 0)
        {
            var missingCredentials = errors.Any(error => error.Field == nameof(command.EmployeeCredentials));
            throw new SaleCreationException(
                missingCredentials ? "invalid_employee_credentials" : "invalid_request",
                missingCredentials ? "Employee credentials are required." : "The Sale request is invalid.",
                missingCredentials ? 401 : 400,
                errors);
        }

        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new SaleCreationException("shop_session_required", "An active ShopSession is required.", 401);

        for (var attempt = 1; ; attempt++)
        {
            ValidatedEmployee actor;
            try
            {
                actor = await employeeValidator.ValidateAsync(
                    command.EmployeeCredentials!,
                    shopSession.CompanyId,
                    EmployeeProtectedOperation.SaleCreate,
                    cancellationToken);
            }
            catch (EmployeeCredentialChallengeException exception)
            {
                throw new SaleCreationException(exception.Code, exception.Message, exception.StatusCode);
            }

            try
            {
                return await repository.CreateAsync(command, actor, cancellationToken);
            }
            catch (RetryableSaleCreationException) when (attempt < 3)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
            catch (RetryableSaleCreationException exception)
            {
                throw new SaleCreationException(
                    "sale_creation_conflict",
                    "The Sale could not be created because of a concurrent change. Retry the request with the same Idempotency-Key.",
                    409,
                    innerException: exception);
            }
        }
    }
}
