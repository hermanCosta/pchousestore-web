using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.Application.Finance.Refunds;

public sealed class PaymentRefundValidator
{
    public IReadOnlyList<PaymentRefundValidationError> Validate(CreatePaymentRefundCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var errors = new List<PaymentRefundValidationError>();
        var targetKind = command.TargetKind?.Trim().ToUpperInvariant();
        if (targetKind is not ("SALE" or "SERVICE_ORDER" or "SERVICE_DEPOSIT"))
            errors.Add(new("TargetKind", "invalid_target_kind", "TargetKind must be SALE, SERVICE_ORDER or SERVICE_DEPOSIT."));
        if (command.TargetId <= 0)
            errors.Add(new("TargetId", "must_be_positive", "TargetId must be positive."));
        if (command.OriginalPaymentTransactionId <= 0)
            errors.Add(new("OriginalPaymentTransactionId", "must_be_positive", "OriginalPaymentTransactionId must be positive."));
        if (command.Allocations is null || command.Allocations.Count == 0)
            errors.Add(new("Allocations", "required", "At least one original tender allocation is required."));
        else
        {
            var seen = new HashSet<long>();
            decimal total = 0m;
            for (var index = 0; index < command.Allocations.Count; index++)
            {
                var allocation = command.Allocations[index];
                if (allocation.OriginalPaymentAllocationId <= 0)
                    errors.Add(new($"Allocations[{index}].OriginalPaymentAllocationId", "must_be_positive", "Original allocation ID must be positive."));
                if (!seen.Add(allocation.OriginalPaymentAllocationId))
                    errors.Add(new($"Allocations[{index}].OriginalPaymentAllocationId", "duplicate_original_allocation", "An original allocation may appear only once in a refund request."));
                if (!IsMoney(allocation.AmountApplied) || allocation.AmountApplied <= 0m)
                    errors.Add(new($"Allocations[{index}].AmountApplied", "invalid_amount", "Refund allocation amount must be positive and have at most two decimal places."));
                try
                {
                    total = checked(total + allocation.AmountApplied);
                }
                catch (OverflowException)
                {
                    errors.Add(new("Allocations", "amount_out_of_range", "The total refund amount is outside the supported range."));
                    break;
                }
            }
            if (total <= 0m || !IsMoney(total))
                errors.Add(new("Allocations", "invalid_total", "The total refund amount must be positive and have at most two decimal places."));
        }
        if (string.IsNullOrWhiteSpace(command.Reason) || command.Reason.Trim().Length > 2000)
            errors.Add(new("Reason", "invalid_reason", "A documented reason of at most 2,000 characters is required."));
        ValidateCredentials(command.EmployeeCredentials, errors);
        ValidateIdempotency(command.IdempotencyKey, errors);
        return errors;
    }

    public IReadOnlyList<PaymentRefundValidationError> Validate(SettlePaymentRefundCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var errors = new List<PaymentRefundValidationError>();
        if (command.RefundTransactionId <= 0)
            errors.Add(new("RefundTransactionId", "must_be_positive", "RefundTransactionId must be positive."));
        if (command.Allocations is null || command.Allocations.Count == 0)
            errors.Add(new("Allocations", "required", "Every pending refund allocation must be settled."));
        else
        {
            var seen = new HashSet<long>();
            for (var index = 0; index < command.Allocations.Count; index++)
            {
                var allocation = command.Allocations[index];
                if (allocation.RefundAllocationId <= 0)
                    errors.Add(new($"Allocations[{index}].RefundAllocationId", "must_be_positive", "Refund allocation ID must be positive."));
                if (!seen.Add(allocation.RefundAllocationId))
                    errors.Add(new($"Allocations[{index}].RefundAllocationId", "duplicate_refund_allocation", "A refund allocation may appear only once."));
                if (allocation.CashPaidOut.HasValue == allocation.CardRefundedAmount.HasValue)
                    errors.Add(new($"Allocations[{index}]", "one_payout_amount_required", "Specify exactly one of CashPaidOut or CardRefundedAmount."));
                if (allocation.CashPaidOut is decimal cash && (!IsMoney(cash) || cash <= 0m))
                    errors.Add(new($"Allocations[{index}].CashPaidOut", "invalid_amount", "CashPaidOut must be positive and have at most two decimal places."));
                if (allocation.CardRefundedAmount is decimal card && (!IsMoney(card) || card <= 0m))
                    errors.Add(new($"Allocations[{index}].CardRefundedAmount", "invalid_amount", "CardRefundedAmount must be positive and have at most two decimal places."));
                if (allocation.ProviderReference?.Length > 200)
                    errors.Add(new($"Allocations[{index}].ProviderReference", "too_long", "ProviderReference cannot exceed 200 characters."));
            }
        }
        ValidateCredentials(command.EmployeeCredentials, errors);
        ValidateIdempotency(command.IdempotencyKey, errors);
        return errors;
    }

    public IReadOnlyList<PaymentRefundValidationError> Validate(VoidPaymentRefundCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var errors = new List<PaymentRefundValidationError>();
        if (command.RefundTransactionId <= 0)
            errors.Add(new("RefundTransactionId", "must_be_positive", "RefundTransactionId must be positive."));
        if (string.IsNullOrWhiteSpace(command.Reason) || command.Reason.Trim().Length > 2000)
            errors.Add(new("Reason", "invalid_reason", "A void reason of at most 2,000 characters is required."));
        ValidateCredentials(command.EmployeeCredentials, errors);
        ValidateIdempotency(command.IdempotencyKey, errors);
        return errors;
    }

    private static bool IsMoney(decimal amount) =>
        amount >= 0m && amount < 100000000000000000m && decimal.Round(amount, 2) == amount;

    private static void ValidateCredentials(
        EmployeeCredentialChallenge? credentials,
        ICollection<PaymentRefundValidationError> errors)
    {
        if (credentials is null ||
            string.IsNullOrWhiteSpace(credentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(credentials.Password))
            errors.Add(new("EmployeeCredentials", "required", "Fresh MANAGER or ADMIN credentials are required."));
    }

    private static void ValidateIdempotency(Guid key, ICollection<PaymentRefundValidationError> errors)
    {
        if (key == Guid.Empty)
            errors.Add(new("Idempotency-Key", "required", "A valid UUID Idempotency-Key is required."));
    }
}

public sealed class PaymentRefundCommandHandler(
    PaymentRefundValidator validator,
    IEmployeeCredentialChallengeValidator employeeValidator,
    IPaymentRefundRepository repository,
    IShopSessionContext shopSession) : IPaymentRefundCommandHandler
{
    public async Task<PaymentRefundDto> CreatePendingAsync(
        CreatePaymentRefundCommand command,
        CancellationToken cancellationToken = default)
    {
        var errors = validator.Validate(command);
        if (errors.Count > 0)
            throw new PaymentRefundException("invalid_request", "The payment refund request is invalid.", 400, errors);
        var actor = await ValidateManagerAsync(command.EmployeeCredentials!, EmployeeProtectedOperation.PaymentRefundCreate, cancellationToken);
        return await repository.CreatePendingAsync(command, actor, cancellationToken);
    }

    public async Task<PaymentRefundDto> SettleAsync(
        SettlePaymentRefundCommand command,
        CancellationToken cancellationToken = default)
    {
        var errors = validator.Validate(command);
        if (errors.Count > 0)
            throw new PaymentRefundException("invalid_request", "The refund settlement request is invalid.", 400, errors);
        var actor = await ValidateManagerAsync(command.EmployeeCredentials!, EmployeeProtectedOperation.PaymentRefundSettle, cancellationToken);
        return await repository.SettleAsync(command, actor, cancellationToken);
    }

    public async Task<PaymentRefundDto> VoidPendingAsync(
        VoidPaymentRefundCommand command,
        CancellationToken cancellationToken = default)
    {
        var errors = validator.Validate(command);
        if (errors.Count > 0)
            throw new PaymentRefundException("invalid_request", "The pending refund void request is invalid.", 400, errors);
        var actor = await ValidateManagerAsync(command.EmployeeCredentials!, EmployeeProtectedOperation.PaymentRefundVoid, cancellationToken);
        return await repository.VoidPendingAsync(command, actor, cancellationToken);
    }

    private async Task<ValidatedEmployee> ValidateManagerAsync(
        EmployeeCredentialChallenge credentials,
        EmployeeProtectedOperation operation,
        CancellationToken cancellationToken)
    {
        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new PaymentRefundException("shop_session_required", "An active ShopSession is required.", 401);
        try
        {
            return await employeeValidator.ValidateAsync(credentials, shopSession.CompanyId, operation, cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new PaymentRefundException(exception.Code, exception.Message, exception.StatusCode, innerException: exception);
        }
    }
}
