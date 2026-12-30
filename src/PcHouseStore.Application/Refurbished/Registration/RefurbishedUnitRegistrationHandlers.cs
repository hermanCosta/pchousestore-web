using PcHouseStore.Application.Security;

namespace PcHouseStore.Application.Refurbished.Registration;

public sealed class RefurbishedUnitRegistrationValidator : IRefurbishedUnitRegistrationValidator
{
    public IReadOnlyList<RefurbishedUnitRegistrationValidationError> Validate(RegisterRefurbishedUnitCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var errors = new List<RefurbishedUnitRegistrationValidationError>();
        if (command.ProductCatalogItemId <= 0) errors.Add(new(nameof(command.ProductCatalogItemId), "must_be_positive", "A valid serialized Product is required."));
        if (command.ConditionGradeId <= 0) errors.Add(new(nameof(command.ConditionGradeId), "must_be_positive", "A valid condition grade is required."));
        if (string.IsNullOrWhiteSpace(command.Brand) || command.Brand.Trim().Length > 160) errors.Add(new(nameof(command.Brand), "invalid_length", "Brand is required and must not exceed 160 characters."));
        if (string.IsNullOrWhiteSpace(command.Model) || command.Model.Trim().Length > 160) errors.Add(new(nameof(command.Model), "invalid_length", "Model is required and must not exceed 160 characters."));
        if (command.ManufacturerName?.Trim().Length > 160) errors.Add(new(nameof(command.ManufacturerName), "too_long", "Manufacturer name must not exceed 160 characters."));
        if (command.SerialNumber?.Trim().Length > 160) errors.Add(new(nameof(command.SerialNumber), "too_long", "Serial number must not exceed 160 characters."));
        if (command.AcquisitionDate == default) errors.Add(new(nameof(command.AcquisitionDate), "required", "Acquisition date is required."));
        if (command.AcquisitionCost < 0 || decimal.Round(command.AcquisitionCost, 2) != command.AcquisitionCost) errors.Add(new(nameof(command.AcquisitionCost), "invalid_amount", "Acquisition cost must be non-negative with at most two decimal places."));
        if (command.SalePrice < 0 || decimal.Round(command.SalePrice, 2) != command.SalePrice) errors.Add(new(nameof(command.SalePrice), "invalid_amount", "Sale price must be non-negative with at most two decimal places."));
        if (command.AcquisitionSource?.Trim().Length > 200) errors.Add(new(nameof(command.AcquisitionSource), "too_long", "Acquisition source must not exceed 200 characters."));
        if (command.AcquisitionReference?.Length > 2000) errors.Add(new(nameof(command.AcquisitionReference), "too_long", "Acquisition reference must not exceed 2000 characters."));
        if (command.AcquisitionNotes?.Length > 5000) errors.Add(new(nameof(command.AcquisitionNotes), "too_long", "Acquisition notes must not exceed 5000 characters."));
        if (command.Description?.Length > 5000) errors.Add(new(nameof(command.Description), "too_long", "Description must not exceed 5000 characters."));
        if (command.KnownCosmeticDefects?.Length > 5000) errors.Add(new(nameof(command.KnownCosmeticDefects), "too_long", "Known cosmetic defects must not exceed 5000 characters."));
        var attributes = command.Attributes ?? [];
        if (attributes.Any(x => x.DefinitionId <= 0)) errors.Add(new(nameof(command.Attributes), "invalid_definition", "Attribute definition identifiers must be positive."));
        if (attributes.Select(x => x.DefinitionId).Distinct().Count() != attributes.Count) errors.Add(new(nameof(command.Attributes), "duplicate_definition", "An attribute definition may be supplied only once."));
        foreach (var attribute in attributes)
        {
            var count = (attribute.TextValue is null ? 0 : 1) + (attribute.NumberValue.HasValue ? 1 : 0) +
                        (attribute.BooleanValue.HasValue ? 1 : 0) + (attribute.DateValue.HasValue ? 1 : 0) + (attribute.OptionValue is null ? 0 : 1);
            if (count != 1) errors.Add(new(nameof(command.Attributes), "exactly_one_value", "Each attribute must contain exactly one typed value."));
        }
        var accessories = command.Accessories ?? [];
        if (accessories.Count > 100) errors.Add(new(nameof(command.Accessories), "too_many", "No more than 100 accessories may be registered at once."));
        if (accessories.Any(x => string.IsNullOrWhiteSpace(x.Name) || x.Name.Trim().Length > 160)) errors.Add(new(nameof(command.Accessories), "invalid_name", "Accessory names are required and must not exceed 160 characters."));
        if (accessories.Any(x => x.Status?.Trim().ToUpperInvariant() is not ("INCLUDED" or "MISSING"))) errors.Add(new(nameof(command.Accessories), "invalid_status", "Accessory status must be INCLUDED or MISSING."));
        if (accessories.Select(x => x.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != accessories.Count) errors.Add(new(nameof(command.Accessories), "duplicate_name", "Accessory names must be unique for a unit."));
        if (command.EmployeeCredentials is null || string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) || string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            errors.Add(new(nameof(command.EmployeeCredentials), "required", "Fresh employee credentials are required."));
        return errors;
    }
}

public sealed class RefurbishedUnitRegistrationCommandHandler(
    IRefurbishedUnitRegistrationValidator validator, IEmployeeCredentialChallengeValidator employeeValidator,
    IRefurbishedUnitRegistrationRepository repository, IShopSessionContext shopSession) : IRefurbishedUnitRegistrationCommandHandler
{
    public async Task<RefurbishedUnitRegisteredDto> HandleAsync(RegisterRefurbishedUnitCommand command, CancellationToken cancellationToken = default)
    {
        var errors = validator.Validate(command);
        if (errors.Count > 0)
        {
            var credentialsMissing = errors.Any(x => x.Field == nameof(command.EmployeeCredentials));
            throw new RefurbishedUnitRegistrationException(credentialsMissing ? "invalid_employee_credentials" : "invalid_request",
                credentialsMissing ? "Employee credentials are required." : "The RefurbishedUnit request is invalid.",
                credentialsMissing ? 401 : 400, errors);
        }
        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new RefurbishedUnitRegistrationException("shop_session_required", "An active ShopSession is required.", 401);

        var normalized = command with
        {
            Brand = command.Brand.Trim(),
            Model = command.Model.Trim(),
            ManufacturerName = NormalizeIdentity(command.ManufacturerName),
            SerialNumber = NormalizeIdentity(command.SerialNumber),
            AcquisitionSource = NormalizeOptional(command.AcquisitionSource),
            AcquisitionReference = NormalizeOptional(command.AcquisitionReference),
            AcquisitionNotes = NormalizeOptional(command.AcquisitionNotes),
            Description = NormalizeOptional(command.Description),
            KnownCosmeticDefects = NormalizeOptional(command.KnownCosmeticDefects),
            Attributes = command.Attributes?.Select(x => x with { TextValue = NormalizeOptional(x.TextValue), OptionValue = NormalizeOptional(x.OptionValue) }).ToArray(),
            Accessories = command.Accessories?.Select(x => x with { Name = x.Name.Trim(), Status = x.Status.Trim().ToUpperInvariant(), Notes = NormalizeOptional(x.Notes) }).ToArray()
        };
        ValidatedEmployee actor;
        try
        {
            actor = await employeeValidator.ValidateAsync(normalized.EmployeeCredentials!, shopSession.CompanyId,
                EmployeeProtectedOperation.RefurbishedUnitRegister, cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new RefurbishedUnitRegistrationException(exception.Code, exception.Message, exception.StatusCode);
        }
        return await repository.RegisterAsync(normalized, actor, cancellationToken);
    }

    private static string? NormalizeOptional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static string? NormalizeIdentity(string? value) => NormalizeOptional(value)?.ToUpperInvariant();
}
