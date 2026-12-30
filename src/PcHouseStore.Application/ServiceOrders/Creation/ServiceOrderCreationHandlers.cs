using PcHouseStore.Application.Security;

namespace PcHouseStore.Application.ServiceOrders.Creation;

public sealed class ServiceOrderCreationValidator : IServiceOrderCreationValidator
{
    public IReadOnlyList<ServiceOrderCreationValidationError> Validate(CreateServiceOrderCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var errors = new List<ServiceOrderCreationValidationError>();
        if (command.CustomerId <= 0)
            errors.Add(new(nameof(command.CustomerId), "must_be_positive", "CustomerId must be positive."));

        var selectingExistingDevice = command.DeviceId.HasValue;
        var registeringNewDevice = command.NewDevice is not null;
        if (selectingExistingDevice == registeringNewDevice)
            errors.Add(new("device", "exactly_one_required", "Select one existing Device or provide a new Device."));
        if (command.DeviceId is <= 0)
            errors.Add(new(nameof(command.DeviceId), "must_be_positive", "DeviceId must be positive."));
        if (command.NewDevice is { } device &&
            (string.IsNullOrWhiteSpace(device.Brand) ||
             string.IsNullOrWhiteSpace(device.Model) ||
             string.IsNullOrWhiteSpace(device.SerialNumber)))
            errors.Add(new("newDevice", "required_fields", "Device brand, model and serial number are required."));

        if (command.FaultIds is null || command.FaultIds.Count == 0)
            errors.Add(new(nameof(command.FaultIds), "at_least_one_required", "At least one Fault is required."));
        else
        {
            if (command.FaultIds.Any(id => id <= 0))
                errors.Add(new(nameof(command.FaultIds), "must_be_positive", "Fault identifiers must be positive."));
            if (command.FaultIds.Distinct().Count() != command.FaultIds.Count)
                errors.Add(new(nameof(command.FaultIds), "duplicates_not_allowed", "A Fault may be selected only once."));
        }

        if (command.Lines is null || command.Lines.Count == 0)
            errors.Add(new(nameof(command.Lines), "at_least_one_required", "At least one Product or Service line is required."));
        else
        {
            for (var index = 0; index < command.Lines.Count; index++)
            {
                var line = command.Lines[index];
                if (line.CatalogItemId <= 0)
                    errors.Add(new($"lines[{index}].catalogueItemId", "must_be_positive", "Catalogue item identifier must be positive."));
                if (line.Quantity <= 0)
                    errors.Add(new($"lines[{index}].quantity", "must_be_positive", "Quantity must be a positive whole number."));
                if (line.Discount < 0 || decimal.Round(line.Discount, 2) != line.Discount)
                    errors.Add(new($"lines[{index}].discount", "invalid_amount", "Discount must be a non-negative amount with no more than two decimal places."));
            }
        }

        if (command.BadSector is < 0)
            errors.Add(new(nameof(command.BadSector), "must_be_non_negative", "Bad-sector count cannot be negative."));

        if (command.InitialNote is { } note && note.Trim().Length > 1000)
            errors.Add(new(nameof(command.InitialNote), "too_long", "Initial notes must not exceed 1000 characters after trimming."));

        if (command.EmployeeCredentials is null ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            errors.Add(new(nameof(command.EmployeeCredentials), "required", "Fresh employee credentials are required."));

        if (command.IdempotencyKey == Guid.Empty)
            errors.Add(new("Idempotency-Key", "required", "A valid UUID Idempotency-Key is required."));

        return errors;
    }
}

public sealed class ServiceOrderCreationCommandHandler(
    IServiceOrderCreationValidator validator,
    IEmployeeCredentialChallengeValidator employeeValidator,
    IServiceOrderCreationRepository repository,
    IShopSessionContext shopSession) : IServiceOrderCreationCommandHandler
{
    public async Task<ServiceOrderCreationResult> HandleAsync(
        CreateServiceOrderCommand command,
        CancellationToken cancellationToken = default)
    {
        var errors = validator.Validate(command);
        if (errors.Count > 0)
        {
            var missingCredentials = errors.Any(error => error.Field == nameof(command.EmployeeCredentials));
            throw new ServiceOrderCreationException(
                missingCredentials ? "invalid_employee_credentials" : "invalid_request",
                missingCredentials ? "Employee credentials are required." : "The ServiceOrder request is invalid.",
                missingCredentials ? 401 : 400,
                errors);
        }

        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new ServiceOrderCreationException("shop_session_required", "An active ShopSession is required.", 401);

        var normalizedCommand = command with
        {
            InitialNote = string.IsNullOrWhiteSpace(command.InitialNote) ? null : command.InitialNote.Trim(),
            NewDevice = command.NewDevice is null
                ? null
                : command.NewDevice with
                {
                    Brand = command.NewDevice.Brand!.Trim(),
                    Model = command.NewDevice.Model!.Trim(),
                    SerialNumber = command.NewDevice.SerialNumber!.Trim()
                }
        };

        for (var attempt = 1; ; attempt++)
        {
            ValidatedEmployee actor;
            try
            {
                actor = await employeeValidator.ValidateAsync(
                    normalizedCommand.EmployeeCredentials!,
                    shopSession.CompanyId,
                    EmployeeProtectedOperation.ServiceOrderCreate,
                    cancellationToken);
            }
            catch (ServiceOrderCreationEmployeeCredentialChallengeException exception)
            {
                throw new ServiceOrderCreationException(exception.Code, exception.Message, exception.StatusCode);
            }

            try
            {
                return await repository.CreateAsync(normalizedCommand, actor, cancellationToken);
            }
            catch (RetryableServiceOrderCreationException) when (attempt < 3)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
            catch (RetryableServiceOrderCreationException exception)
            {
                throw new ServiceOrderCreationException(
                    "service_order_creation_conflict",
                    "The ServiceOrder could not be created because of a concurrent change. Retry the request with the same Idempotency-Key.",
                    409,
                    innerException: exception);
            }
        }
    }
}

public sealed class ServiceOrderCreationEmployeeCredentialChallengeException(
    string code,
    string message,
    int statusCode) : Exception(message)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}
