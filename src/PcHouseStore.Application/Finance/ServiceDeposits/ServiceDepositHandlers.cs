using PcHouseStore.Application.Security;
using PcHouseStore.Application.Finance.PaymentReceipts;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.Application.Finance.ServiceDeposits;

public sealed class ServiceDepositValidator(TimeProvider timeProvider)
{
    private static readonly HashSet<string> Purposes =
        ["PARTS_PREORDER", "BOOKING_ADVANCE", "SECURITY", "OTHER"];

    public IReadOnlyList<ServiceDepositValidationError> Validate(ForfeitServiceDepositCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var errors = new List<ServiceDepositValidationError>();
        if (command.ServiceOrderId <= 0)
            errors.Add(new("ServiceOrderId", "invalid_service_order_id", "A valid ServiceOrder id is required."));
        if (command.ServiceDepositId <= 0)
            errors.Add(new("ServiceDepositId", "invalid_service_deposit_id", "A valid ServiceDeposit id is required."));
        if (command.Amount <= 0m || command.Amount >= 100000000000000000m ||
            decimal.Round(command.Amount, 2) != command.Amount)
            errors.Add(new("Amount", "invalid_amount", "Forfeiture amount must be positive and have at most two decimal places."));
        if (string.IsNullOrWhiteSpace(command.Reason) || command.Reason.Trim().Length > 2000)
            errors.Add(new("Reason", "invalid_reason", "A reason of at most 2,000 characters is required."));
        if (string.IsNullOrWhiteSpace(command.TermsSnapshot) || command.TermsSnapshot.Trim().Length > 8000)
            errors.Add(new("TermsSnapshot", "invalid_terms_snapshot", "A non-empty terms snapshot of at most 8,000 characters is required."));
        if (string.IsNullOrWhiteSpace(command.EvidenceReference) || command.EvidenceReference.Trim().Length > 1000)
            errors.Add(new("EvidenceReference", "invalid_evidence_reference", "A documented evidence reference of at most 1,000 characters is required."));
        if (command.EmployeeCredentials is null ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            errors.Add(new("EmployeeCredentials", "required", "Fresh manager credentials are required."));
        if (command.IdempotencyKey == Guid.Empty)
            errors.Add(new("Idempotency-Key", "required", "A valid UUID Idempotency-Key is required."));
        return errors;
    }

    public IReadOnlyList<ServiceDepositValidationError> Validate(ApplyServiceDepositCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var errors = new List<ServiceDepositValidationError>();
        if (command.ServiceOrderId <= 0)
            errors.Add(new("ServiceOrderId", "invalid_service_order_id", "A valid ServiceOrder id is required."));
        if (command.ServiceDepositId <= 0)
            errors.Add(new("ServiceDepositId", "invalid_service_deposit_id", "A valid ServiceDeposit id is required."));
        if (command.ServiceOrderItemId is <= 0)
            errors.Add(new("ServiceOrderItemId", "invalid_service_order_item_id", "ServiceOrderItem id must be positive when supplied."));
        if (command.AmountApplied <= 0m || command.AmountApplied >= 100000000000000000m ||
            decimal.Round(command.AmountApplied, 2) != command.AmountApplied)
            errors.Add(new("AmountApplied", "invalid_amount", "Applied amount must be positive, within the supported range and have at most two decimal places."));
        if (command.EmployeeCredentials is null ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            errors.Add(new("EmployeeCredentials", "required", "Fresh employee credentials are required."));
        if (command.IdempotencyKey == Guid.Empty)
            errors.Add(new("Idempotency-Key", "required", "A valid UUID Idempotency-Key is required."));
        return errors;
    }

    public IReadOnlyList<ServiceDepositValidationError> Validate(RecordServiceDepositReceiptCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var errors = new List<ServiceDepositValidationError>();
        if (command.ServiceOrderId <= 0)
            errors.Add(new("ServiceOrderId", "invalid_service_order_id", "A valid ServiceOrder id is required."));
        if (command.ServiceDepositId <= 0)
            errors.Add(new("ServiceDepositId", "invalid_service_deposit_id", "A valid ServiceDeposit id is required."));

        var paymentErrors = new PaymentReceiptValidator().Validate(new RecordServiceOrderPaymentCommand(
            command.ServiceOrderId,
            command.Allocations,
            command.EmployeeCredentials,
            command.IdempotencyKey));
        errors.AddRange(paymentErrors.Select(error =>
            new ServiceDepositValidationError(error.Field, error.Code, error.Message)));
        return errors;
    }

    public IReadOnlyList<ServiceDepositValidationError> Validate(CreateServiceDepositCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var errors = new List<ServiceDepositValidationError>();

        if (command.ServiceOrderId <= 0)
            errors.Add(new("ServiceOrderId", "invalid_service_order_id", "A valid ServiceOrder id is required."));

        var purpose = command.Purpose?.Trim().ToUpperInvariant();
        if (purpose is null || !Purposes.Contains(purpose))
            errors.Add(new("Purpose", "invalid_purpose", "Purpose must be PARTS_PREORDER, BOOKING_ADVANCE, SECURITY or OTHER."));

        if (command.TargetAmount <= 0m || decimal.Round(command.TargetAmount, 2) != command.TargetAmount)
            errors.Add(new("TargetAmount", "invalid_target_amount", "Target amount must be positive and have at most two decimal places."));

        if (string.IsNullOrWhiteSpace(command.TermsSnapshot) || command.TermsSnapshot.Trim().Length > 8000)
            errors.Add(new("TermsSnapshot", "invalid_terms_snapshot", "A non-empty terms snapshot of at most 8,000 characters is required."));

        if (command.Notes?.Length > 2000)
            errors.Add(new("Notes", "notes_too_long", "Notes cannot exceed 2,000 characters."));

        if (purpose == "OTHER" && string.IsNullOrWhiteSpace(command.Notes))
            errors.Add(new("Notes", "other_purpose_description_required", "OTHER deposits require a purpose description in notes."));

        if (command.ValidUntil is DateTime validUntil &&
            (validUntil.Kind != DateTimeKind.Utc || validUntil <= timeProvider.GetUtcNow().UtcDateTime))
            errors.Add(new("ValidUntil", "invalid_valid_until", "ValidUntil must be a future UTC timestamp when supplied."));

        if (command.EmployeeCredentials is null ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            errors.Add(new("EmployeeCredentials", "employee_credentials_required", "Fresh employee credentials are required."));

        if (command.IdempotencyKey == Guid.Empty)
            errors.Add(new("Idempotency-Key", "idempotency_key_required", "A valid UUID Idempotency-Key header is required."));

        return errors;
    }
}

public sealed class ServiceDepositCommandHandler(
    ServiceDepositValidator validator,
    IEmployeeCredentialChallengeValidator employeeValidator,
    IServiceDepositRepository repository,
    IShopSessionContext shopSession) : IServiceDepositCommandHandler
{
    public async Task<ServiceDepositDto> CreateAsync(
        CreateServiceDepositCommand command,
        CancellationToken cancellationToken = default)
    {
        var errors = validator.Validate(command);
        if (errors.Count > 0)
            throw new ServiceDepositException(
                "invalid_request", "The ServiceDeposit creation request is invalid.", 400, errors);

        ValidatedEmployee actor;
        try
        {
            actor = await employeeValidator.ValidateAsync(
                command.EmployeeCredentials!,
                shopSession.CompanyId,
                EmployeeProtectedOperation.ServiceDepositCreate,
                cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new ServiceDepositException(
                exception.Code, exception.Message, exception.StatusCode, innerException: exception);
        }

        return await repository.CreateAsync(command, actor, cancellationToken);
    }
    public async Task<DepositForfeitureDto> ForfeitAsync(
        ForfeitServiceDepositCommand command,
        CancellationToken cancellationToken = default)
    {
        var errors = validator.Validate(command);
        if (errors.Count > 0)
            throw new ServiceDepositException(
                "invalid_request", "The deposit forfeiture request is invalid.", 400, errors);

        ValidatedEmployee actor;
        try
        {
            actor = await employeeValidator.ValidateAsync(
                command.EmployeeCredentials!,
                shopSession.CompanyId,
                EmployeeProtectedOperation.ServiceDepositForfeit,
                cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new ServiceDepositException(
                exception.Code, exception.Message, exception.StatusCode, innerException: exception);
        }

        return await repository.ForfeitAsync(command, actor, cancellationToken);
    }

    public async Task<DepositApplicationDto> ApplyAsync(
        ApplyServiceDepositCommand command,
        CancellationToken cancellationToken = default)
    {
        var errors = validator.Validate(command);
        if (errors.Count > 0)
            throw new ServiceDepositException(
                "invalid_request", "The deposit application request is invalid.", 400, errors);

        ValidatedEmployee actor;
        try
        {
            actor = await employeeValidator.ValidateAsync(
                command.EmployeeCredentials!,
                shopSession.CompanyId,
                EmployeeProtectedOperation.ServiceDepositApply,
                cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new ServiceDepositException(
                exception.Code, exception.Message, exception.StatusCode, innerException: exception);
        }

        return await repository.ApplyAsync(command, actor, cancellationToken);
    }

    public async Task<ServiceDepositReceiptDto> RecordReceiptAsync(
        RecordServiceDepositReceiptCommand command,
        CancellationToken cancellationToken = default)
    {
        var errors = validator.Validate(command);
        if (errors.Count > 0)
            throw new ServiceDepositException(
                "invalid_request", "The ServiceDeposit receipt request is invalid.", 400, errors);

        ValidatedEmployee actor;
        try
        {
            actor = await employeeValidator.ValidateAsync(
                command.EmployeeCredentials!,
                shopSession.CompanyId,
                EmployeeProtectedOperation.ServiceDepositReceipt,
                cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new ServiceDepositException(
                exception.Code, exception.Message, exception.StatusCode, innerException: exception);
        }

        return await repository.RecordReceiptAsync(command, actor, cancellationToken);
    }

}
