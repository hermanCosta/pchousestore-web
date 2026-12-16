using PcHouseStore.Application.Finance.PaymentReceipts;
using PcHouseStore.Application.Finance.ServiceDeposits;
using PcHouseStore.Application.Security;

namespace PcHouseStore.UnitTests;

public sealed class ServiceDepositApplicationTests
{
    [Theory]
    [InlineData("EMPLOYEE", true)]
    [InlineData("MANAGER", true)]
    [InlineData("ADMIN", true)]
    [InlineData("TECHNICIAN", false)]
    [InlineData(null, false)]
    public void ReceiptPermission_AllowsOnlySupportedEmployeeProfiles(string? profile, bool expected)
    {
        Assert.Equal(expected, ServiceDepositReceiptPermission.IsAllowedProfile(profile));
    }

    [Theory]
    [InlineData("EMPLOYEE", true)]
    [InlineData("MANAGER", true)]
    [InlineData("ADMIN", true)]
    [InlineData("TECHNICIAN", false)]
    [InlineData(null, false)]
    public void ApplicationPermission_AllowsOnlySupportedEmployeeProfiles(string? profile, bool expected)
    {
        Assert.Equal(expected, ServiceDepositApplyPermission.IsAllowedProfile(profile));
    }

    [Theory]
    [InlineData("MANAGER", true)]
    [InlineData("EMPLOYEE", false)]
    [InlineData("ADMIN", false)]
    [InlineData("TECHNICIAN", false)]
    [InlineData(null, false)]
    public void ForfeiturePermission_IsManagerOnly(string? profile, bool expected)
    {
        Assert.Equal(expected, ServiceDepositForfeitPermission.IsAllowedProfile(profile));
    }

    [Fact]
    public void ForfeitureValidator_RequiresAmountReasonTermsEvidenceAndFreshCredentials()
    {
        var command = ValidForfeitureCommand() with
        {
            Amount = 0m,
            Reason = " ",
            TermsSnapshot = "",
            EvidenceReference = "",
            IdempotencyKey = Guid.Empty
        };

        var errors = new ServiceDepositValidator(TimeProvider.System).Validate(command);

        Assert.Contains(errors, error => error.Field == "Amount");
        Assert.Contains(errors, error => error.Field == "Reason");
        Assert.Contains(errors, error => error.Field == "TermsSnapshot");
        Assert.Contains(errors, error => error.Field == "EvidenceReference");
        Assert.Contains(errors, error => error.Field == "Idempotency-Key");
    }

    [Fact]
    public async Task Handler_ValidatesManagerForDepositForfeitureBeforeRepository()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new ServiceDepositCommandHandler(
            new ServiceDepositValidator(TimeProvider.System),
            employeeValidator,
            repository,
            new TestShopSession(71, 82));

        var result = await handler.ForfeitAsync(ValidForfeitureCommand());

        Assert.Equal(EmployeeProtectedOperation.ServiceDepositForfeit, employeeValidator.Operation);
        Assert.Equal(71, employeeValidator.CompanyId);
        Assert.Equal(91, repository.ForfeitureActor!.EmployeeId);
        Assert.Equal("901", result.EventId);
        Assert.Equal(15m, result.Amount);
    }

    [Fact]
    public void ApplicationValidator_AcceptsValidAmountAndOptionalServiceOrderItem()
    {
        var command = ValidApplicationCommand();

        Assert.Empty(new ServiceDepositValidator(TimeProvider.System).Validate(command));
    }

    [Fact]
    public void ApplicationValidator_RejectsInvalidIdsAmountAndMissingIdempotency()
    {
        var command = ValidApplicationCommand() with
        {
            ServiceOrderId = 0,
            ServiceDepositId = 0,
            ServiceOrderItemId = -1,
            AmountApplied = 0m,
            IdempotencyKey = Guid.Empty
        };

        var errors = new ServiceDepositValidator(TimeProvider.System).Validate(command);

        Assert.Contains(errors, error => error.Field == "ServiceOrderId");
        Assert.Contains(errors, error => error.Field == "ServiceDepositId");
        Assert.Contains(errors, error => error.Field == "ServiceOrderItemId");
        Assert.Contains(errors, error => error.Field == "AmountApplied");
        Assert.Contains(errors, error => error.Field == "Idempotency-Key");
    }

    [Fact]
    public async Task Handler_ValidatesEmployeeForDepositApplicationBeforeRepository()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new ServiceDepositCommandHandler(
            new ServiceDepositValidator(TimeProvider.System),
            employeeValidator,
            repository,
            new TestShopSession(71, 82));

        var result = await handler.ApplyAsync(ValidApplicationCommand());

        Assert.Equal(EmployeeProtectedOperation.ServiceDepositApply, employeeValidator.Operation);
        Assert.Equal(71, employeeValidator.CompanyId);
        Assert.Equal(91, repository.ApplicationActor!.EmployeeId);
        Assert.Equal("801", result.Id);
        Assert.Equal(75m, result.BalanceDue);
    }

    [Fact]
    public void ReceiptValidator_AcceptsCashAndCardAllocations()
    {
        var command = ValidReceiptCommand();

        Assert.Empty(new ServiceDepositValidator(TimeProvider.System).Validate(command));
    }

    [Fact]
    public void ReceiptValidator_RejectsInvalidTargetsAndPaymentAllocations()
    {
        var command = ValidReceiptCommand() with
        {
            ServiceOrderId = 0,
            ServiceDepositId = 0,
            Allocations =
            [
                new PaymentReceiptAllocation("CASH", 10m, 10m, 1m),
                new PaymentReceiptAllocation("CARD", 5m, ProviderReference: null)
            ],
            IdempotencyKey = Guid.Empty
        };

        var errors = new ServiceDepositValidator(TimeProvider.System).Validate(command);

        Assert.Contains(errors, error => error.Field == "ServiceOrderId");
        Assert.Contains(errors, error => error.Field == "ServiceDepositId");
        Assert.Contains(errors, error => error.Field == "allocations[0].cash");
        Assert.Contains(errors, error => error.Field == "allocations[1].providerReference");
        Assert.Contains(errors, error => error.Field == "Idempotency-Key");
    }

    [Fact]
    public async Task Handler_ValidatesEmployeeForDepositReceiptBeforeRepository()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new ServiceDepositCommandHandler(
            new ServiceDepositValidator(TimeProvider.System),
            employeeValidator,
            repository,
            new TestShopSession(71, 82));

        var result = await handler.RecordReceiptAsync(ValidReceiptCommand());

        Assert.Equal(EmployeeProtectedOperation.ServiceDepositReceipt, employeeValidator.Operation);
        Assert.Equal(71, employeeValidator.CompanyId);
        Assert.Equal(91, repository.ReceiptActor!.EmployeeId);
        Assert.Equal("901", result.PaymentTransactionId);
        Assert.Equal("350", result.ServiceDepositId);
        Assert.Equal(25m, result.AvailableHeld);
    }

    [Fact]
    public async Task Handler_RejectsInvalidReceiptBeforeCredentialValidationOrPersistence()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new ServiceDepositCommandHandler(
            new ServiceDepositValidator(TimeProvider.System),
            employeeValidator,
            repository,
            new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<ServiceDepositException>(() =>
            handler.RecordReceiptAsync(ValidReceiptCommand() with { Allocations = [] }));

        Assert.Equal(400, exception.StatusCode);
        Assert.False(employeeValidator.Called);
        Assert.Null(repository.ReceiptCommand);
    }

    private static ForfeitServiceDepositCommand ValidForfeitureCommand() => new(
        1201,
        350,
        15m,
        "Customer accepted disclosed supplier cost.",
        "Accepted terms snapshot",
        "supplier-invoice:INV-100",
        new EmployeeCredentialChallenge("manager", "secret"),
        Guid.NewGuid());

    private static ApplyServiceDepositCommand ValidApplicationCommand() => new(
        1201,
        350,
        4501,
        25m,
        new EmployeeCredentialChallenge("employee", "secret"),
        Guid.NewGuid());

    private static RecordServiceDepositReceiptCommand ValidReceiptCommand() => new(
        1201,
        350,
        [
            new PaymentReceiptAllocation("CASH", 10m, 10m, 0m),
            new PaymentReceiptAllocation("CARD", 15m, ProviderReference: "terminal-approval-901")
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

    private sealed class CapturingRepository : IServiceDepositRepository
    {
        public RecordServiceDepositReceiptCommand? ReceiptCommand { get; private set; }
        public ValidatedEmployee? ReceiptActor { get; private set; }
        public ValidatedEmployee? ApplicationActor { get; private set; }
        public ValidatedEmployee? ForfeitureActor { get; private set; }

        public Task<ServiceDepositDto> CreateAsync(
            CreateServiceDepositCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<DepositForfeitureDto> ForfeitAsync(
            ForfeitServiceDepositCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            ForfeitureActor = actor;
            return Task.FromResult(new DepositForfeitureDto(
                "901", "350", command.Amount, 10m, "PARTIALLY_DISPOSED",
                command.Reason, command.TermsSnapshot, command.EvidenceReference,
                DateTime.UtcNow, actor.EmployeeId, actor.EmployeeNameSnapshot));
        }

        public Task<DepositApplicationDto> ApplyAsync(
            ApplyServiceDepositCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            ApplicationActor = actor;
            return Task.FromResult(new DepositApplicationDto(
                "801", "350", "1201", command.ServiceOrderItemId?.ToString(),
                command.AmountApplied, 25m, "PARTIALLY_DISPOSED", 75m,
                DateTime.UtcNow, actor.EmployeeId, actor.EmployeeNameSnapshot));
        }

        public Task<ServiceDepositReceiptDto> RecordReceiptAsync(
            RecordServiceDepositReceiptCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            ReceiptCommand = command;
            ReceiptActor = actor;
            var now = DateTime.UtcNow;
            return Task.FromResult(new ServiceDepositReceiptDto(
                "901", "350", "DEPOSIT_RECEIPT", "SETTLED", 25m, "EUR",
                now, now, 25m, "PARTIALLY_FUNDED", []));
        }
    }
}
