using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.Application.ServiceOrders.Edit;

public sealed class ServiceOrderEditValidator
{
    public IReadOnlyList<ServiceOrderEditValidationError> Validate(EditServiceOrderCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var errors = new List<ServiceOrderEditValidationError>();
        if (command.ServiceOrderId <= 0)
            errors.Add(new(nameof(command.ServiceOrderId), "invalid_format", "ServiceOrderId must be a positive identifier."));

        var hasExistingDevice = command.DeviceId.HasValue;
        var hasNewDevice = command.NewDeviceBrand is not null || command.NewDeviceModel is not null || command.NewDeviceSerialNumber is not null;
        if (hasExistingDevice == hasNewDevice)
            errors.Add(new("device", "exactly_one_required", "Select one existing Device or provide a complete new Device."));
        if (command.DeviceId is <= 0)
            errors.Add(new(nameof(command.DeviceId), "invalid_format", "DeviceId must be positive."));
        if (hasNewDevice && (string.IsNullOrWhiteSpace(command.NewDeviceBrand) ||
            string.IsNullOrWhiteSpace(command.NewDeviceModel) || string.IsNullOrWhiteSpace(command.NewDeviceSerialNumber)))
            errors.Add(new("newDevice", "required_fields", "Device brand, model and serial number are required."));

        if (command.FaultIds is null || command.FaultIds.Count == 0)
            errors.Add(new(nameof(command.FaultIds), "at_least_one_required", "At least one Fault is required."));
        else
        {
            if (command.FaultIds.Any(id => id <= 0))
                errors.Add(new(nameof(command.FaultIds), "invalid_format", "Fault identifiers must be positive."));
            if (command.FaultIds.Distinct().Count() != command.FaultIds.Count)
                errors.Add(new(nameof(command.FaultIds), "duplicates_not_allowed", "A Fault may be selected only once."));
        }

        if (command.Lines is null || command.Lines.Count == 0)
            errors.Add(new(nameof(command.Lines), "at_least_one_required", "At least one Product or Service line is required."));
        else
        {
            var ids = command.Lines.Where(line => line.Id.HasValue).Select(line => line.Id!.Value).ToArray();
            if (ids.Any(id => id <= 0))
                errors.Add(new(nameof(command.Lines), "invalid_line_id", "Existing line identifiers must be positive."));
            if (ids.Distinct().Count() != ids.Length)
                errors.Add(new(nameof(command.Lines), "duplicate_line_id", "An existing line may be submitted only once."));
            for (var index = 0; index < command.Lines.Count; index++)
            {
                var line = command.Lines[index];
                if (line.CatalogItemId <= 0)
                    errors.Add(new($"lines[{index}].catalogItemId", "invalid_format", "Catalogue item identifier must be positive."));
                if (line.Quantity <= 0)
                    errors.Add(new($"lines[{index}].quantity", "must_be_positive", "Quantity must be a positive whole number."));
                if (line.UnitPrice < 0 || decimal.Round(line.UnitPrice, 2) != line.UnitPrice)
                    errors.Add(new($"lines[{index}].unitPrice", "invalid_amount", "Unit price must be non-negative with no more than two decimal places."));
                if (line.Discount < 0 || decimal.Round(line.Discount, 2) != line.Discount)
                    errors.Add(new($"lines[{index}].discount", "invalid_amount", "Discount must be non-negative with no more than two decimal places."));
            }
        }

        if (command.BadSector is < 0)
            errors.Add(new(nameof(command.BadSector), "must_be_non_negative", "Bad-sector count cannot be negative."));
        if (command.Note is { } note && note.Trim().Length > 1000)
            errors.Add(new(nameof(command.Note), "too_long", "The edit note must not exceed 1000 characters."));
        if (command.EmployeeCredentials is null || string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            errors.Add(new(nameof(command.EmployeeCredentials), "required", "Fresh employee credentials are required."));
        if (command.IdempotencyKey == Guid.Empty)
            errors.Add(new("Idempotency-Key", "required", "A valid UUID Idempotency-Key is required."));
        return errors;
    }
}

public sealed class ServiceOrderEditCommandHandler(ServiceOrderEditValidator validator,
    IEmployeeCredentialChallengeValidator employeeValidator, IServiceOrderEditRepository repository,
    IShopSessionContext shopSession) : IServiceOrderEditCommandHandler
{
    public async Task<ServiceOrderEditResult> HandleAsync(EditServiceOrderCommand command, CancellationToken cancellationToken = default)
    {
        var errors = validator.Validate(command);
        if (errors.Count > 0)
        {
            var credentialsMissing = errors.Any(error => error.Field == nameof(command.EmployeeCredentials));
            throw new ServiceOrderEditException(credentialsMissing ? "invalid_employee_credentials" : "invalid_request",
                credentialsMissing ? "Fresh employee credentials are required." : "The ServiceOrder edit request is invalid.",
                credentialsMissing ? 401 : 400, errors);
        }
        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new ServiceOrderEditException("shop_session_required", "An active ShopSession is required.", 401);

        ValidatedEmployee actor;
        try
        {
            actor = await employeeValidator.ValidateAsync(command.EmployeeCredentials!, shopSession.CompanyId,
                EmployeeProtectedOperation.ServiceOrderEdit, cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new ServiceOrderEditException(exception.Code, exception.Message, exception.StatusCode);
        }

        var normalized = command with
        {
            NewDeviceBrand = command.NewDeviceBrand?.Trim(),
            NewDeviceModel = command.NewDeviceModel?.Trim(),
            NewDeviceSerialNumber = command.NewDeviceSerialNumber?.Trim(),
            Note = string.IsNullOrWhiteSpace(command.Note) ? null : command.Note.Trim()
        };
        try
        {
            return await repository.EditAsync(normalized, actor, cancellationToken);
        }
        catch (RetryableServiceOrderEditException exception)
        {
            throw new ServiceOrderEditException("service_order_edit_conflict",
                "The ServiceOrder changed concurrently. Reload it and retry with a new Idempotency-Key.",
                409, innerException: exception);
        }
    }
}

public static class ServiceOrderEditPermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is
        "EMPLOYEE" or "MANAGER" or "ADMIN";
}
