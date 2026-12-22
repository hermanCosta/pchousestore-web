using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.Application.Stock.Transfers;

public sealed record RegisterStockTransferDiscrepancyCommand(
    long StockTransferId,
    long? StockTransferLineId,
    string? DiscrepancyType,
    int ExpectedQuantity,
    int ObservedQuantity,
    string? Reason,
    string? Notes,
    IReadOnlyList<string>? Evidence,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record StockTransferDiscrepancyRegisteredDto(
    long Id,
    long StockTransferId,
    long? StockTransferLineId,
    string DiscrepancyType,
    int ExpectedQuantity,
    int ObservedQuantity,
    string Reason,
    string? Notes,
    IReadOnlyList<string> Evidence,
    long EmployeeId,
    string EmployeeNameSnapshot,
    DateTime ReportedAtUtc,
    string Status);

public sealed record ResolveStockTransferDiscrepancyCommand(
    long StockTransferId,
    long DiscrepancyId,
    string? Reason,
    EmployeeCredentialChallenge? EmployeeCredentials,
    Guid IdempotencyKey);

public sealed record StockTransferDiscrepancyResolvedDto(
    long Id,
    long StockTransferId,
    string Status,
    string ResolutionReason,
    DateTime ResolvedAtUtc,
    long ResolvedByEmployeeId,
    string EmployeeNameSnapshot);

public interface IStockTransferDiscrepancyResolutionRepository
{
    Task<StockTransferDiscrepancyResolvedDto> ResolveAsync(
        ResolveStockTransferDiscrepancyCommand command,
        long companyId,
        long destinationShopId,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
}

public interface IStockTransferDiscrepancyResolutionCommandHandler
{
    Task<StockTransferDiscrepancyResolvedDto> HandleAsync(
        ResolveStockTransferDiscrepancyCommand command,
        CancellationToken cancellationToken = default);
}

public sealed class StockTransferDiscrepancyResolutionCommandHandler(
    IEmployeeCredentialChallengeValidator employeeValidator,
    IStockTransferDiscrepancyResolutionRepository repository,
    IShopSessionContext shopSession) : IStockTransferDiscrepancyResolutionCommandHandler
{
    public async Task<StockTransferDiscrepancyResolvedDto> HandleAsync(
        ResolveStockTransferDiscrepancyCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.StockTransferId <= 0 || command.DiscrepancyId <= 0)
            throw Invalid("Positive StockTransfer and discrepancy identifiers are required.");
        if (string.IsNullOrWhiteSpace(command.Reason) || command.Reason.Trim().Length > 500)
            throw Invalid("An administrative resolution reason between 1 and 500 characters is required.");
        if (command.EmployeeCredentials is null ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            throw new StockTransferDiscrepancyException(
                "invalid_employee_credentials",
                "Fresh employee credentials are required for administrative discrepancy resolution.",
                401);
        if (command.IdempotencyKey == Guid.Empty)
            throw Invalid("A valid UUID Idempotency-Key header is required.");

        var companyId = shopSession.CompanyId;
        var destinationShopId = shopSession.ShopId;
        if (companyId <= 0 || destinationShopId <= 0)
            throw new StockTransferDiscrepancyException(
                "shop_session_required", "A valid authenticated destination ShopSession is required.", 401);

        ValidatedEmployee actor;
        try
        {
            actor = await employeeValidator.ValidateAsync(
                command.EmployeeCredentials,
                companyId,
                EmployeeProtectedOperation.StockTransferDiscrepancyResolve,
                cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new StockTransferDiscrepancyException(
                exception.Code, exception.Message, exception.StatusCode, exception);
        }

        if (!StockTransferDiscrepancyResolvePermission.IsAllowedProfile(actor.Profile))
            throw new StockTransferDiscrepancyException(
                "employee_permission_denied",
                "Only MANAGER or ADMIN may resolve a StockTransfer discrepancy administratively.",
                403);

        var normalized = command with { Reason = command.Reason.Trim() };
        return await repository.ResolveAsync(
            normalized, companyId, destinationShopId, actor, cancellationToken);
    }

    private static StockTransferDiscrepancyException Invalid(string message) =>
        new("invalid_request", message, 400);
}

public sealed class StockTransferDiscrepancyException(
    string code, string message, int statusCode, Exception? innerException = null)
    : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}

public interface IStockTransferDiscrepancyRepository
{
    Task<StockTransferDiscrepancyRegisteredDto> RegisterAsync(
        RegisterStockTransferDiscrepancyCommand command,
        long companyId,
        long destinationShopId,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
}

public interface IStockTransferDiscrepancyCommandHandler
{
    Task<StockTransferDiscrepancyRegisteredDto> HandleAsync(
        RegisterStockTransferDiscrepancyCommand command,
        CancellationToken cancellationToken = default);
}

public sealed class StockTransferDiscrepancyValidator
{
    private static readonly HashSet<string> SupportedTypes =
        new(StringComparer.Ordinal) { "SHORT", "DAMAGED", "OVERAGE", "OTHER" };

    public void Validate(RegisterStockTransferDiscrepancyCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.StockTransferId <= 0)
            throw Invalid("A positive StockTransfer identifier is required.");
        if (command.StockTransferLineId is <= 0)
            throw Invalid("StockTransferLineId must be positive when supplied.");

        var type = command.DiscrepancyType?.Trim().ToUpperInvariant();
        if (type is null || !SupportedTypes.Contains(type))
            throw Invalid("DiscrepancyType must be SHORT, DAMAGED, OVERAGE or OTHER.");
        if (command.ExpectedQuantity < 0 || command.ObservedQuantity < 0)
            throw Invalid("Expected and observed quantities cannot be negative.");
        if (type == "SHORT" && command.ExpectedQuantity <= command.ObservedQuantity)
            throw Invalid("A SHORT discrepancy requires observed quantity below expected quantity.");
        if (type == "OVERAGE" && command.ObservedQuantity <= command.ExpectedQuantity)
            throw Invalid("An OVERAGE discrepancy requires observed quantity above expected quantity.");
        if (type == "DAMAGED" && (command.ExpectedQuantity <= 0 || command.ObservedQuantity <= 0))
            throw Invalid("A DAMAGED discrepancy requires positive expected and observed quantities.");

        if (string.IsNullOrWhiteSpace(command.Reason) || command.Reason.Trim().Length > 500)
            throw Invalid("A reason between 1 and 500 characters is required.");
        if (command.Notes?.Length > 4000)
            throw Invalid("Notes cannot exceed 4000 characters.");
        if (command.Evidence is { Count: > 20 } ||
            command.Evidence?.Any(item => string.IsNullOrWhiteSpace(item) || item.Length > 2000) == true)
            throw Invalid("Evidence must contain at most 20 non-empty references of at most 2000 characters each.");

        if (command.EmployeeCredentials is null ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            throw new StockTransferDiscrepancyException(
                "invalid_employee_credentials",
                "Fresh employee credentials are required to register a StockTransfer discrepancy.",
                401);
        if (command.IdempotencyKey == Guid.Empty)
            throw Invalid("A valid UUID Idempotency-Key header is required.");
    }

    private static StockTransferDiscrepancyException Invalid(string message) =>
        new("invalid_request", message, 400);
}

public sealed class StockTransferDiscrepancyCommandHandler(
    StockTransferDiscrepancyValidator validator,
    IEmployeeCredentialChallengeValidator employeeValidator,
    IStockTransferDiscrepancyRepository repository,
    IShopSessionContext shopSession) : IStockTransferDiscrepancyCommandHandler
{
    public async Task<StockTransferDiscrepancyRegisteredDto> HandleAsync(
        RegisterStockTransferDiscrepancyCommand command,
        CancellationToken cancellationToken = default)
    {
        validator.Validate(command);

        var companyId = shopSession.CompanyId;
        var destinationShopId = shopSession.ShopId;
        if (companyId <= 0 || destinationShopId <= 0)
            throw new StockTransferDiscrepancyException(
                "shop_session_required", "A valid authenticated ShopSession is required.", 401);

        ValidatedEmployee actor;
        try
        {
            actor = await employeeValidator.ValidateAsync(
                command.EmployeeCredentials!,
                companyId,
                EmployeeProtectedOperation.StockTransferDiscrepancyRegister,
                cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new StockTransferDiscrepancyException(
                exception.Code, exception.Message, exception.StatusCode, exception);
        }

        var normalized = command with
        {
            DiscrepancyType = command.DiscrepancyType!.Trim().ToUpperInvariant(),
            Reason = command.Reason!.Trim(),
            Notes = string.IsNullOrWhiteSpace(command.Notes) ? null : command.Notes.Trim(),
            Evidence = command.Evidence?.Select(item => item.Trim()).ToArray() ?? []
        };

        return await repository.RegisterAsync(
            normalized, companyId, destinationShopId, actor, cancellationToken);
    }
}

public static class StockTransferDiscrepancyRegisterPermission
{
    public static bool IsAllowedProfile(string? profile) => profile?.Trim().ToUpperInvariant() is
        "EMPLOYEE" or "MANAGER" or "ADMIN";
}

public static class StockTransferDiscrepancyResolvePermission
{
    public static bool IsAllowedProfile(string? profile) =>
        profile?.Trim().ToUpperInvariant() is "MANAGER" or "ADMIN";
}
