using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.Application.Stock.Transfers;

public sealed record RegisterStockTransferUnitDiscrepancyCommand(
    long StockTransferId,
    long StockTransferUnitLineId,
    string? DiscrepancyType,
    string? ObservedAssetCode,
    string? ObservedManufacturer,
    string? ObservedSerialNumber,
    string? ObservedBrand,
    string? ObservedModel,
    string? ObservedConditionGradeCode,
    string? ObservedFunctionalTestStatus,
    string? ObservedKnownCosmeticDefects,
    string? Reason,
    string? Notes,
    IReadOnlyList<string>? Evidence,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record StockTransferUnitDiscrepancyRegisteredDto(
    long Id,
    long StockTransferId,
    long StockTransferUnitLineId,
    string DiscrepancyType,
    string ExpectedIdentitySnapshot,
    string ObservedIdentitySnapshot,
    string ExpectedConditionSnapshot,
    string ObservedConditionSnapshot,
    string Reason,
    string? Notes,
    IReadOnlyList<string> Evidence,
    long EmployeeId,
    string EmployeeNameSnapshot,
    DateTime ReportedAtUtc,
    string Status);

public interface IStockTransferUnitDiscrepancyRepository
{
    Task<StockTransferUnitDiscrepancyRegisteredDto> RegisterAsync(
        RegisterStockTransferUnitDiscrepancyCommand command, long companyId,
        long destinationShopId, ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
}

public interface IStockTransferUnitDiscrepancyCommandHandler
{
    Task<StockTransferUnitDiscrepancyRegisteredDto> HandleAsync(
        RegisterStockTransferUnitDiscrepancyCommand command,
        CancellationToken cancellationToken = default);
}

public sealed class StockTransferUnitDiscrepancyValidator
{
    private static readonly HashSet<string> Types = new(StringComparer.Ordinal)
        { "IDENTITY_MISMATCH", "CONDITION", "DAMAGED", "OTHER" };

    public void Validate(RegisterStockTransferUnitDiscrepancyCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.StockTransferId <= 0 || command.StockTransferUnitLineId <= 0)
            throw Invalid("Positive StockTransfer and serialized line identifiers are required.");
        if (command.DiscrepancyType is null || !Types.Contains(command.DiscrepancyType.Trim().ToUpperInvariant()))
            throw Invalid("DiscrepancyType must be IDENTITY_MISMATCH, CONDITION, DAMAGED or OTHER.");
        if (string.IsNullOrWhiteSpace(command.Reason) || command.Reason.Trim().Length > 500)
            throw Invalid("A reason between 1 and 500 characters is required.");
        if (command.Notes?.Length > 4000)
            throw Invalid("Notes cannot exceed 4000 characters.");
        if (command.Evidence is { Count: > 20 } ||
            command.Evidence?.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 2000) == true)
            throw Invalid("Evidence must contain at most 20 non-empty references of at most 2000 characters each.");
        if (command.DiscrepancyType?.Trim().Equals("IDENTITY_MISMATCH", StringComparison.OrdinalIgnoreCase) == true &&
            string.IsNullOrWhiteSpace(command.ObservedAssetCode) &&
            string.IsNullOrWhiteSpace(command.ObservedManufacturer) &&
            string.IsNullOrWhiteSpace(command.ObservedSerialNumber) &&
            string.IsNullOrWhiteSpace(command.ObservedBrand) &&
            string.IsNullOrWhiteSpace(command.ObservedModel))
            throw Invalid("At least one observed identity value is required for an IDENTITY_MISMATCH.");
        if (command.DiscrepancyType?.Trim().Equals("CONDITION", StringComparison.OrdinalIgnoreCase) == true &&
            string.IsNullOrWhiteSpace(command.ObservedConditionGradeCode) &&
            string.IsNullOrWhiteSpace(command.ObservedFunctionalTestStatus) &&
            string.IsNullOrWhiteSpace(command.ObservedKnownCosmeticDefects))
            throw Invalid("At least one observed condition value is required for a CONDITION discrepancy.");
        if (command.DiscrepancyType?.Trim().Equals("DAMAGED", StringComparison.OrdinalIgnoreCase) == true &&
            string.IsNullOrWhiteSpace(command.ObservedConditionGradeCode) &&
            string.IsNullOrWhiteSpace(command.ObservedFunctionalTestStatus) &&
            string.IsNullOrWhiteSpace(command.ObservedKnownCosmeticDefects))
            throw Invalid("A DAMAGED discrepancy requires observed condition evidence.");
        if (command.ObservedAssetCode?.Length > 32 ||
            command.ObservedManufacturer?.Length > 160 ||
            command.ObservedSerialNumber?.Length > 160 ||
            command.ObservedBrand?.Length > 160 ||
            command.ObservedModel?.Length > 160 ||
            command.ObservedConditionGradeCode?.Length > 1 ||
            command.ObservedFunctionalTestStatus?.Length > 24 ||
            command.ObservedKnownCosmeticDefects?.Length > 5000)
            throw Invalid("One or more observed serialized-unit fields exceed their supported length.");
        if (command.ObservedConditionGradeCode is not null &&
            command.ObservedConditionGradeCode.Trim().ToUpperInvariant() is not ("A" or "B" or "C"))
            throw Invalid("ObservedConditionGradeCode must be A, B or C.");
        if (command.ObservedFunctionalTestStatus is not null &&
            command.ObservedFunctionalTestStatus.Trim().ToUpperInvariant() is not ("NOT_TESTED" or "IN_PROGRESS" or "PASSED" or "FAILED"))
            throw Invalid("ObservedFunctionalTestStatus is not supported.");
        if (command.EmployeeCredentials is null ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            throw new StockTransferDiscrepancyException("invalid_employee_credentials",
                "Fresh employee credentials are required to register a serialized discrepancy.", 401);
        if (command.IdempotencyKey == Guid.Empty)
            throw Invalid("A valid UUID Idempotency-Key header is required.");
    }

    private static StockTransferDiscrepancyException Invalid(string message) => new("invalid_request", message, 400);
}

public sealed class StockTransferUnitDiscrepancyCommandHandler(
    StockTransferUnitDiscrepancyValidator validator,
    IEmployeeCredentialChallengeValidator employeeValidator,
    IStockTransferUnitDiscrepancyRepository repository,
    IShopSessionContext shopSession) : IStockTransferUnitDiscrepancyCommandHandler
{
    public async Task<StockTransferUnitDiscrepancyRegisteredDto> HandleAsync(
        RegisterStockTransferUnitDiscrepancyCommand command, CancellationToken cancellationToken = default)
    {
        validator.Validate(command);
        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new StockTransferDiscrepancyException("shop_session_required", "A valid destination ShopSession is required.", 401);
        ValidatedEmployee actor;
        try
        {
            actor = await employeeValidator.ValidateAsync(command.EmployeeCredentials!, shopSession.CompanyId,
                EmployeeProtectedOperation.StockTransferDiscrepancyRegister, cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new StockTransferDiscrepancyException(exception.Code, exception.Message, exception.StatusCode, exception);
        }
        if (!StockTransferDiscrepancyRegisterPermission.IsAllowedProfile(actor.Profile))
            throw new StockTransferDiscrepancyException("employee_permission_denied",
                "The employee is not allowed to register a StockTransfer discrepancy.", 403);
        var normalized = command with
        {
            DiscrepancyType = command.DiscrepancyType!.Trim().ToUpperInvariant(),
            ObservedAssetCode = Normalize(command.ObservedAssetCode),
            ObservedManufacturer = Normalize(command.ObservedManufacturer),
            ObservedSerialNumber = Normalize(command.ObservedSerialNumber),
            ObservedBrand = Normalize(command.ObservedBrand),
            ObservedModel = Normalize(command.ObservedModel),
            ObservedConditionGradeCode = Normalize(command.ObservedConditionGradeCode)?.ToUpperInvariant(),
            ObservedFunctionalTestStatus = Normalize(command.ObservedFunctionalTestStatus)?.ToUpperInvariant(),
            ObservedKnownCosmeticDefects = Normalize(command.ObservedKnownCosmeticDefects),
            Reason = command.Reason!.Trim(),
            Notes = Normalize(command.Notes),
            Evidence = command.Evidence?.Select(x => x.Trim()).ToArray() ?? []
        };
        return await repository.RegisterAsync(normalized, shopSession.CompanyId, shopSession.ShopId, actor, cancellationToken);
    }

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
