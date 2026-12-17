using PcHouseStore.Application.Finance.PaymentReceipts;
using PcHouseStore.Application.Security;

namespace PcHouseStore.UnitTests;

public sealed class PaymentReceiptApplicationTests
{
    [Fact]
    public void Validator_AcceptsCashAndCardAllocationsWithDistinctTenderRules()
    {
        var errors = new PaymentReceiptValidator().Validate(ValidCommand());

        Assert.Empty(errors);
    }

    [Fact]
    public void Validator_RejectsInvalidCashChangeCardCashFieldsAndMissingApprovalReference()
    {
        var command = ValidCommand() with
        {
            Allocations =
            [
                new PaymentReceiptAllocation("CASH", 10m, 10m, 1m),
                new PaymentReceiptAllocation("CARD", 5m, 5m, 0m, null)
            ]
        };

        var errors = new PaymentReceiptValidator().Validate(command);

        Assert.Contains(errors, error => error.Field == "allocations[0].cash");
        Assert.Contains(errors, error => error.Field == "allocations[1].cash");
        Assert.Contains(errors, error => error.Field == "allocations[1].providerReference");
    }

    [Fact]
    public void Validator_RejectsUnsupportedMethodPrecisionAndMissingIdempotencyKey()
    {
        var command = ValidCommand() with
        {
            Allocations = [new PaymentReceiptAllocation("CHEQUE", 1.001m)],
            IdempotencyKey = Guid.Empty
        };

        var errors = new PaymentReceiptValidator().Validate(command);

        Assert.Contains(errors, error => error.Code == "unsupported_method");
        Assert.Contains(errors, error => error.Code == "invalid_amount");
        Assert.Contains(errors, error => error.Field == "Idempotency-Key");
    }

    [Fact]
    public async Task Handler_ValidatesEmployeeForPaymentOperationBeforeRepository()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new PaymentReceiptCommandHandler(
            new PaymentReceiptValidator(), employeeValidator, repository, new TestShopSession(71, 82));

        var result = await handler.HandleAsync(ValidCommand());

        Assert.Equal(EmployeeProtectedOperation.ServiceOrderPayment, employeeValidator.Operation);
        Assert.Equal(71, employeeValidator.CompanyId);
        Assert.Equal(91, repository.Actor!.EmployeeId);
        Assert.Equal("501", result.Id);
    }

    [Fact]
    public async Task Handler_RejectsInvalidRequestBeforeCredentialValidationOrPersistence()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new PaymentReceiptCommandHandler(
            new PaymentReceiptValidator(), employeeValidator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<PaymentReceiptException>(() =>
            handler.HandleAsync(ValidCommand() with { Allocations = [] }));

        Assert.Equal(400, exception.StatusCode);
        Assert.False(employeeValidator.Called);
        Assert.Null(repository.Command);
    }

    [Fact]
    public void Validator_AcceptsSalePaymentUsingTheSharedTenderRules()
    {
        var command = new RecordSalePaymentCommand(
            2001,
            [new PaymentReceiptAllocation("CASH", 12m, 15m, 3m)],
            new EmployeeCredentialChallenge("employee", "secret"),
            Guid.NewGuid());

        Assert.Empty(new PaymentReceiptValidator().Validate(command));
    }

    [Fact]
    public async Task Handler_ValidatesEmployeeForSalePaymentBeforeRepository()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new PaymentReceiptCommandHandler(
            new PaymentReceiptValidator(), employeeValidator, repository, new TestShopSession(71, 82));

        var result = await handler.HandleSaleAsync(new RecordSalePaymentCommand(
            2001,
            [new PaymentReceiptAllocation("CARD", 15m, ProviderReference: "terminal-approval-2")],
            new EmployeeCredentialChallenge("employee", "secret"),
            Guid.NewGuid()));

        Assert.Equal(EmployeeProtectedOperation.SalePayment, employeeValidator.Operation);
        Assert.Equal(71, employeeValidator.CompanyId);
        Assert.Equal(91, repository.Actor!.EmployeeId);
        Assert.Equal("SALE", result.TargetType);
        Assert.Equal("2001", result.TargetId);
    }

    [Fact]
    public async Task Handler_RejectsInvalidSalePaymentBeforeCredentialValidationOrPersistence()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new PaymentReceiptCommandHandler(
            new PaymentReceiptValidator(), employeeValidator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<PaymentReceiptException>(() =>
            handler.HandleSaleAsync(new RecordSalePaymentCommand(2001, [],
                new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid())));

        Assert.Equal(400, exception.StatusCode);
        Assert.False(employeeValidator.Called);
        Assert.Null(repository.SaleCommand);
    }

    private static RecordServiceOrderPaymentCommand ValidCommand() => new(
        1001,
        [
            new PaymentReceiptAllocation("CASH", 10m, 10m, 0m),
            new PaymentReceiptAllocation("CARD", 5m, ProviderReference: "terminal-approval-1")
        ],
        new EmployeeCredentialChallenge("employee", "secret"),
        Guid.NewGuid());

    private sealed class TestShopSession(long companyId, long shopId) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }

    private sealed class CapturingEmployeeValidator : IEmployeeCredentialChallengeValidator
    {
        public bool Called { get; private set; }
        public long CompanyId { get; private set; }
        public EmployeeProtectedOperation Operation { get; private set; }

        public Task<ValidatedEmployee> ValidateAsync(
            EmployeeCredentialChallenge challenge,
            long companyId,
            EmployeeProtectedOperation operation,
            CancellationToken cancellationToken = default)
        {
            Called = true;
            CompanyId = companyId;
            Operation = operation;
            return Task.FromResult(new ValidatedEmployee(91, "Snapshot Employee", "EMPLOYEE"));
        }
    }

    private sealed class CapturingRepository : IPaymentReceiptRepository
    {
        public RecordServiceOrderPaymentCommand? Command { get; private set; }
        public RecordSalePaymentCommand? SaleCommand { get; private set; }
        public ValidatedEmployee? Actor { get; private set; }

        public Task<PaymentReceiptDto> RecordSalePaymentAsync(
            RecordSalePaymentCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            SaleCommand = command;
            Actor = actor;
            return Task.FromResult(new PaymentReceiptDto(
                "502", "SALE", command.SaleId.ToString(), "PAYMENT", "SETTLED", 15m, "EUR",
                DateTime.UtcNow, DateTime.UtcNow, 0m, []));
        }

        public Task<PaymentReceiptDto> RecordServiceOrderPaymentAsync(
            RecordServiceOrderPaymentCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            Command = command;
            Actor = actor;
            return Task.FromResult(new PaymentReceiptDto(
                "501", "SERVICE_ORDER", "1001", "PAYMENT", "SETTLED", 15m, "EUR",
                DateTime.UtcNow, DateTime.UtcNow, 5m, []));
        }
    }
}
