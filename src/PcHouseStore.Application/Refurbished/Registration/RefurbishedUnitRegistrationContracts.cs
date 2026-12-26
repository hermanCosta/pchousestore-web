using PcHouseStore.Application.Security;

namespace PcHouseStore.Application.Refurbished.Registration;

public sealed record RefurbishedUnitAttributeInput(long DefinitionId, string? TextValue = null, decimal? NumberValue = null, bool? BooleanValue = null, DateOnly? DateValue = null, string? OptionValue = null);
public sealed record RefurbishedUnitAccessoryInput(string Name, string Status, string? Notes = null);

public sealed record RegisterRefurbishedUnitCommand(
    long ProductCatalogItemId, long ConditionGradeId, string Brand, string Model,
    string? ManufacturerName, string? SerialNumber, DateOnly AcquisitionDate,
    decimal AcquisitionCost, decimal SalePrice, string? AcquisitionSource,
    string? AcquisitionReference, string? AcquisitionNotes, string? Description,
    string? KnownCosmeticDefects, IReadOnlyList<RefurbishedUnitAttributeInput>? Attributes,
    IReadOnlyList<RefurbishedUnitAccessoryInput>? Accessories, EmployeeCredentialChallenge? EmployeeCredentials);

public sealed record RefurbishedUnitRegisteredDto(string Id, string AssetCode, string Status, string FunctionalTestStatus,
    string Brand, string Model, DateOnly AcquisitionDate, decimal AcquisitionCost, decimal SalePrice, DateTime CreatedAtUtc);

public sealed record RefurbishedUnitRegistrationValidationError(string Field, string Code, string Message);
public sealed class RefurbishedUnitRegistrationException(string code, string message, int statusCode,
    IReadOnlyList<RefurbishedUnitRegistrationValidationError>? errors = null, Exception? innerException = null)
    : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
    public IReadOnlyList<RefurbishedUnitRegistrationValidationError> Errors { get; } = errors ?? [];
}
public interface IRefurbishedUnitRegistrationValidator
{
    IReadOnlyList<RefurbishedUnitRegistrationValidationError> Validate(RegisterRefurbishedUnitCommand command);
}
public interface IRefurbishedUnitRegistrationRepository
{
    Task<RefurbishedUnitRegisteredDto> RegisterAsync(RegisterRefurbishedUnitCommand command, ValidatedEmployee actor, CancellationToken cancellationToken = default);
}
public interface IRefurbishedUnitRegistrationCommandHandler
{
    Task<RefurbishedUnitRegisteredDto> HandleAsync(RegisterRefurbishedUnitCommand command, CancellationToken cancellationToken = default);
}
