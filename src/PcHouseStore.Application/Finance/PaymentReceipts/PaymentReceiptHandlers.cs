using PcHouseStore.Application.Security;

namespace PcHouseStore.Application.Finance.PaymentReceipts;

public sealed class PaymentReceiptValidator
{
    public IReadOnlyList<PaymentReceiptValidationError> Validate(RecordServiceOrderPaymentCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var errors = new List<PaymentReceiptValidationError>();
        if (command.ServiceOrderId <= 0)
            errors.Add(new(nameof(command.ServiceOrderId), "must_be_positive", "ServiceOrderId must be positive."));
        if (command.Allocations is null || command.Allocations.Count == 0)
            errors.Add(new("allocations", "at_least_one_required", "At least one payment allocation is required."));
        else
        {
            decimal total = 0m;
            for (var i = 0; i < command.Allocations.Count; i++)
            {
                var allocation = command.Allocations[i];
                var field = $"allocations[{i}]";
                var method = allocation.PaymentMethodCode?.Trim().ToUpperInvariant();
                if (method is not ("CASH" or "CARD"))
                    errors.Add(new($"{field}.paymentMethodCode", "unsupported_method", "Payment method must be CASH or CARD."));
                if (allocation.AmountApplied <= 0m || decimal.Round(allocation.AmountApplied, 2) != allocation.AmountApplied)
                    errors.Add(new($"{field}.amountApplied", "invalid_amount", "Applied amount must be positive with no more than two decimal places."));
                try { total = checked(total + allocation.AmountApplied); }
                catch (OverflowException) { errors.Add(new("allocations", "amount_out_of_range", "Allocation total is outside the supported range.")); }
                if (method == "CASH")
                {
                    if (allocation.AmountTendered is null || allocation.ChangeAmount is null ||
                        allocation.AmountTendered < allocation.AmountApplied || allocation.ChangeAmount < 0m ||
                        decimal.Round(allocation.AmountTendered ?? 0m, 2) != allocation.AmountTendered ||
                        decimal.Round(allocation.ChangeAmount ?? 0m, 2) != allocation.ChangeAmount ||
                        allocation.ChangeAmount > allocation.AmountTendered ||
                        allocation.AmountTendered - allocation.ChangeAmount != allocation.AmountApplied)
                        errors.Add(new($"{field}.cash", "invalid_cash_tender", "CASH requires tendered amount and change, where tendered minus change equals applied amount."));
                    if (allocation.ProviderReference is not null)
                        errors.Add(new($"{field}.providerReference", "not_supported_for_cash", "Provider reference is only supported for CARD."));
                }
                else if (method == "CARD")
                {
                    if (allocation.AmountTendered is not null || allocation.ChangeAmount is not null)
                        errors.Add(new($"{field}.cash", "not_allowed_for_card", "CARD allocations must not include cash tender or change."));
                    if (string.IsNullOrWhiteSpace(allocation.ProviderReference) || allocation.ProviderReference.Trim().Length > 200)
                        errors.Add(new($"{field}.providerReference", "required", "A terminal approval reference of at most 200 characters is required for CARD."));
                }
            }
            if (total <= 0m || total >= 100000000000000000m)
                errors.Add(new("allocations", "amount_out_of_range", "Payment total is outside the supported range."));
        }

        if (command.EmployeeCredentials is null ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            errors.Add(new(nameof(command.EmployeeCredentials), "required", "Fresh employee credentials are required."));
        if (command.IdempotencyKey == Guid.Empty)
            errors.Add(new("Idempotency-Key", "required", "A valid UUID Idempotency-Key is required."));
        return errors;
    }
}

public sealed class PaymentReceiptCommandHandler(
    PaymentReceiptValidator validator,
    IEmployeeCredentialChallengeValidator employeeValidator,
    IPaymentReceiptRepository repository,
    IShopSessionContext shopSession) : IPaymentReceiptCommandHandler
{
    public async Task<PaymentReceiptDto> HandleAsync(
        RecordServiceOrderPaymentCommand command,
        CancellationToken cancellationToken = default)
    {
        var errors = validator.Validate(command);
        if (errors.Count > 0)
        {
            var missingCredentials = errors.Any(error => error.Field == nameof(command.EmployeeCredentials));
            throw new PaymentReceiptException(
                missingCredentials ? "invalid_employee_credentials" : "invalid_request",
                missingCredentials ? "Employee credentials are required." : "The payment receipt request is invalid.",
                missingCredentials ? 401 : 400, errors);
        }
        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new PaymentReceiptException("shop_session_required", "An active ShopSession is required.", 401);

        ValidatedEmployee actor;
        try
        {
            actor = await employeeValidator.ValidateAsync(
                command.EmployeeCredentials!,
                shopSession.CompanyId,
                EmployeeProtectedOperation.ServiceOrderPayment,
                cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new PaymentReceiptException(exception.Code, exception.Message, exception.StatusCode);
        }

        return await repository.RecordServiceOrderPaymentAsync(command, actor, cancellationToken);
    }
}
