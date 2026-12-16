using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.Application.Finance.CashClosing;

public sealed class CashClosingValidator
{
    private static readonly decimal[] Denominations =
        [500m, 200m, 100m, 50m, 20m, 10m, 5m, 2m, 1m, 0.50m, 0.20m, 0.10m, 0.05m, 0.02m, 0.01m];

    public IReadOnlyList<CashClosingValidationError> Validate(OpenDailyClosingCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var errors = new List<CashClosingValidationError>();
        if (!IsMoney(command.OpeningFloat) || command.OpeningFloat < 0m)
            errors.Add(new("OpeningFloat", "invalid_opening_float", "Opening float must be non-negative and have at most two decimal places."));
        ValidateManagerCredentials(command.EmployeeCredentials, errors);
        ValidateIdempotency(command.IdempotencyKey, errors);
        return errors;
    }

    public IReadOnlyList<CashClosingValidationError> Validate(RecordCashMovementCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var errors = new List<CashClosingValidationError>();
        var type = command.MovementType?.Trim().ToUpperInvariant();
        if (type is not ("CASH_IN" or "CASH_OUT" or "SAFE_DROP"))
            errors.Add(new("MovementType", "invalid_movement_type", "Movement type must be CASH_IN, CASH_OUT or SAFE_DROP."));
        if (!IsMoney(command.Amount) || command.Amount <= 0m)
            errors.Add(new("Amount", "invalid_amount", "Cash movement amount must be positive and have at most two decimal places."));
        if (string.IsNullOrWhiteSpace(command.Reason) || command.Reason.Trim().Length > 2000)
            errors.Add(new("Reason", "invalid_reason", "A reason of at most 2,000 characters is required."));
        ValidateEmployeeCredentials(command.EmployeeCredentials, errors);
        ValidateIdempotency(command.IdempotencyKey, errors);
        return errors;
    }

    public IReadOnlyList<CashClosingValidationError> Validate(CloseDailyClosingCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var errors = new List<CashClosingValidationError>();
        if (command.Denominations is null)
            errors.Add(new("Denominations", "required", "A cash count list is required; use an empty list when the drawer contains no cash."));
        else
        {
            var seen = new HashSet<decimal>();
            for (var index = 0; index < command.Denominations.Count; index++)
            {
                var item = command.Denominations[index];
                if (!Denominations.Contains(item.Denomination))
                    errors.Add(new($"Denominations[{index}].Denomination", "unsupported_denomination", "The denomination is not supported."));
                if (!seen.Add(item.Denomination))
                    errors.Add(new($"Denominations[{index}].Denomination", "duplicate_denomination", "Each denomination can be supplied only once."));
                if (item.Quantity <= 0)
                    errors.Add(new($"Denominations[{index}].Quantity", "invalid_quantity", "Quantity must be a positive integer."));
            }
        }
        if (command.VarianceReason?.Length > 2000)
            errors.Add(new("VarianceReason", "reason_too_long", "Variance reason cannot exceed 2,000 characters."));
        ValidateManagerCredentials(command.EmployeeCredentials, errors);
        ValidateIdempotency(command.IdempotencyKey, errors);
        return errors;
    }

    public IReadOnlyList<CashClosingValidationError> Validate(CreateDailyClosingCorrectionCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var errors = new List<CashClosingValidationError>();
        if (command.DailyClosingId <= 0)
            errors.Add(new("DailyClosingId", "must_be_positive", "DailyClosingId must be positive."));
        if (!IsSignedMoney(command.SignedAmount) || command.SignedAmount == 0m)
            errors.Add(new("SignedAmount", "invalid_signed_amount", "Correction amount must be non-zero and have at most two decimal places."));
        if (string.IsNullOrWhiteSpace(command.Reason) || command.Reason.Trim().Length > 2000)
            errors.Add(new("Reason", "invalid_reason", "A reason of at most 2,000 characters is required."));
        ValidateManagerCredentials(command.EmployeeCredentials, errors);
        ValidateIdempotency(command.IdempotencyKey, errors);
        return errors;
    }

    private static bool IsSignedMoney(decimal amount) =>
        amount > -100000000000000000m &&
        amount < 100000000000000000m &&
        decimal.Round(amount, 2) == amount;

    private static bool IsMoney(decimal amount) =>
        amount >= 0m && amount < 100000000000000000m && decimal.Round(amount, 2) == amount;

    private static void ValidateEmployeeCredentials(
        EmployeeCredentialChallenge? credentials,
        ICollection<CashClosingValidationError> errors)
    {
        if (credentials is null ||
            string.IsNullOrWhiteSpace(credentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(credentials.Password))
            errors.Add(new("EmployeeCredentials", "required", "Fresh employee credentials are required."));
    }

    private static void ValidateManagerCredentials(
        EmployeeCredentialChallenge? credentials,
        ICollection<CashClosingValidationError> errors)
    {
        if (credentials is null ||
            string.IsNullOrWhiteSpace(credentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(credentials.Password))
            errors.Add(new("EmployeeCredentials", "required", "Fresh MANAGER or ADMIN credentials are required."));
    }

    private static void ValidateIdempotency(Guid key, ICollection<CashClosingValidationError> errors)
    {
        if (key == Guid.Empty)
            errors.Add(new("Idempotency-Key", "required", "A valid UUID Idempotency-Key is required."));
    }
}

public sealed class CashClosingCommandHandler(
    CashClosingValidator validator,
    IEmployeeCredentialChallengeValidator employeeValidator,
    ICashClosingRepository repository,
    IShopSessionContext shopSession) : ICashClosingCommandHandler
{
    public Task<DailyClosingDto?> GetCurrentAsync(CancellationToken cancellationToken = default) =>
        repository.GetCurrentAsync(cancellationToken);

    public async Task<DailyClosingDto> OpenAsync(
        OpenDailyClosingCommand command,
        CancellationToken cancellationToken = default)
    {
        var errors = validator.Validate(command);
        if (errors.Count > 0)
            throw new CashClosingException("invalid_request", "The daily cash opening request is invalid.", 400, errors);
        var actor = await ValidateManagerAsync(command.EmployeeCredentials!, EmployeeProtectedOperation.DailyCashOpen, cancellationToken);
        return await repository.OpenAsync(command, actor, cancellationToken);
    }

    public async Task<CashMovementDto> RecordMovementAsync(
        RecordCashMovementCommand command,
        CancellationToken cancellationToken = default)
    {
        var errors = validator.Validate(command);
        if (errors.Count > 0)
            throw new CashClosingException("invalid_request", "The cash movement request is invalid.", 400, errors);
        var actor = await ValidateManagerAsync(command.EmployeeCredentials!, EmployeeProtectedOperation.DailyCashMovement, cancellationToken);
        return await repository.RecordMovementAsync(command, actor, cancellationToken);
    }

    public async Task<DailyClosingDto> CloseAsync(
        CloseDailyClosingCommand command,
        CancellationToken cancellationToken = default)
    {
        var errors = validator.Validate(command);
        if (errors.Count > 0)
            throw new CashClosingException("invalid_request", "The daily cash closing request is invalid.", 400, errors);
        var actor = await ValidateManagerAsync(command.EmployeeCredentials!, EmployeeProtectedOperation.DailyCashClose, cancellationToken);
        return await repository.CloseAsync(command, actor, cancellationToken);
    }

    public async Task<DailyClosingCorrectionDto> CreateCorrectionAsync(
        CreateDailyClosingCorrectionCommand command,
        CancellationToken cancellationToken = default)
    {
        var errors = validator.Validate(command);
        if (errors.Count > 0)
            throw new CashClosingException("invalid_request", "The daily cash correction request is invalid.", 400, errors);
        var actor = await ValidateManagerAsync(command.EmployeeCredentials!, EmployeeProtectedOperation.DailyCashCorrection, cancellationToken);
        return await repository.CreateCorrectionAsync(command, actor, cancellationToken);
    }

    private async Task<ValidatedEmployee> ValidateManagerAsync(
        EmployeeCredentialChallenge credentials,
        EmployeeProtectedOperation operation,
        CancellationToken cancellationToken)
    {
        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new CashClosingException("shop_session_required", "An active ShopSession is required.", 401);
        try
        {
            return await employeeValidator.ValidateAsync(credentials, shopSession.CompanyId, operation, cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new CashClosingException(exception.Code, exception.Message, exception.StatusCode, innerException: exception);
        }
    }
}
