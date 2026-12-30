using System.Text.Json;
using PcHouseStore.Application.Security;

namespace PcHouseStore.Application.Refurbished.Inspections;

public sealed record RefurbishedInspectionItemResult(string ItemId, string Result, string? Notes = null);
public sealed record SubmitRefurbishedUnitInspectionCommand(
    long RefurbishedUnitId, long ConditionGradeId, string? KnownCosmeticDefects,
    string? Notes, IReadOnlyList<RefurbishedInspectionItemResult>? Results,
    EmployeeCredentialChallenge? EmployeeCredentials);
public sealed record RefurbishedUnitInspectionSubmittedDto(
    string InspectionId, string RefurbishedUnitId, string ChecklistVersion,
    string FunctionalTestStatus, string UnitStatus, DateTime InspectedAtUtc);
public sealed record RefurbishedInspectionValidationError(string Field, string Code, string Message);
public sealed class RefurbishedUnitInspectionException(string code, string message, int statusCode,
    IReadOnlyList<RefurbishedInspectionValidationError>? errors = null, Exception? innerException = null)
    : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
    public IReadOnlyList<RefurbishedInspectionValidationError> Errors { get; } = errors ?? [];
}
public interface IRefurbishedUnitInspectionRepository
{
    Task<RefurbishedUnitInspectionSubmittedDto> SubmitAsync(
        SubmitRefurbishedUnitInspectionCommand command, ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
}
public interface IRefurbishedUnitInspectionCommandHandler
{
    Task<RefurbishedUnitInspectionSubmittedDto> HandleAsync(
        SubmitRefurbishedUnitInspectionCommand command, CancellationToken cancellationToken = default);
}
public sealed class RefurbishedUnitInspectionValidator
{
    public IReadOnlyList<RefurbishedInspectionValidationError> Validate(SubmitRefurbishedUnitInspectionCommand command)
    {
        var errors = new List<RefurbishedInspectionValidationError>();
        if (command.RefurbishedUnitId <= 0) errors.Add(new(nameof(command.RefurbishedUnitId), "must_be_positive", "A valid RefurbishedUnit is required."));
        if (command.ConditionGradeId <= 0) errors.Add(new(nameof(command.ConditionGradeId), "must_be_positive", "A valid condition grade is required."));
        if (command.KnownCosmeticDefects?.Length > 5000) errors.Add(new(nameof(command.KnownCosmeticDefects), "too_long", "Known cosmetic defects must not exceed 5000 characters."));
        if (command.Notes?.Length > 5000) errors.Add(new(nameof(command.Notes), "too_long", "Inspection notes must not exceed 5000 characters."));
        var results = command.Results ?? [];
        if (results.Count is 0 or > 100) errors.Add(new(nameof(command.Results), "invalid_count", "Inspection must contain between 1 and 100 checklist results."));
        if (results.Any(x => x is null))
        {
            errors.Add(new(nameof(command.Results), "null_item", "Checklist result entries cannot be null."));
            return errors;
        }
        if (results.Any(x => string.IsNullOrWhiteSpace(x.ItemId) || x.ItemId.Trim().Length > 80))
            errors.Add(new(nameof(command.Results), "invalid_item_id", "Each checklist result requires an item identifier of at most 80 characters."));
        if (results.Select(x => x.ItemId.Trim()).Distinct(StringComparer.Ordinal).Count() != results.Count)
            errors.Add(new(nameof(command.Results), "duplicate_item", "Each checklist item may be submitted only once."));
        if (results.Any(x => x.Result?.Trim().ToUpperInvariant() is not ("PASS" or "FAIL" or "NOT_TESTED")))
            errors.Add(new(nameof(command.Results), "invalid_result", "Checklist results must be PASS, FAIL or NOT_TESTED."));
        if (results.Any(x => x.Notes?.Length > 2000))
            errors.Add(new(nameof(command.Results), "notes_too_long", "Checklist item notes must not exceed 2000 characters."));
        if (command.EmployeeCredentials is null || string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            errors.Add(new(nameof(command.EmployeeCredentials), "required", "Fresh employee credentials are required."));
        return errors;
    }
}
public sealed class RefurbishedUnitInspectionCommandHandler(
    RefurbishedUnitInspectionValidator validator,
    IEmployeeCredentialChallengeValidator employeeValidator,
    IRefurbishedUnitInspectionRepository repository,
    IShopSessionContext shopSession) : IRefurbishedUnitInspectionCommandHandler
{
    public async Task<RefurbishedUnitInspectionSubmittedDto> HandleAsync(
        SubmitRefurbishedUnitInspectionCommand command, CancellationToken cancellationToken = default)
    {
        var errors = validator.Validate(command);
        if (errors.Count > 0)
        {
            var missingCredentials = errors.Any(x => x.Field == nameof(command.EmployeeCredentials));
            throw new RefurbishedUnitInspectionException(
                missingCredentials ? "invalid_employee_credentials" : "invalid_request",
                missingCredentials ? "Fresh employee credentials are required." : "The inspection request is invalid.",
                missingCredentials ? 401 : 400, errors);
        }
        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new RefurbishedUnitInspectionException("shop_session_required", "An active ShopSession is required.", 401);
        var normalized = command with
        {
            KnownCosmeticDefects = Normalize(command.KnownCosmeticDefects),
            Notes = Normalize(command.Notes),
            Results = command.Results!.Select(x => x with
            {
                ItemId = x.ItemId.Trim(),
                Result = x.Result.Trim().ToUpperInvariant(),
                Notes = Normalize(x.Notes)
            }).ToArray()
        };
        ValidatedEmployee actor;
        try
        {
            actor = await employeeValidator.ValidateAsync(normalized.EmployeeCredentials!,
                shopSession.CompanyId, EmployeeProtectedOperation.RefurbishedUnitInspect, cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new RefurbishedUnitInspectionException(exception.Code, exception.Message, exception.StatusCode);
        }
        return await repository.SubmitAsync(normalized, actor, cancellationToken);
    }
    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
