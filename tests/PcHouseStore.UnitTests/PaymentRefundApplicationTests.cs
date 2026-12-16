using PcHouseStore.Application.Finance.Refunds;
using PcHouseStore.Application.Security;

namespace PcHouseStore.UnitTests;

public sealed class PaymentRefundApplicationTests
{
    [Theory]
    [InlineData("MANAGER", true)]
    [InlineData("ADMIN", true)]
    [InlineData("EMPLOYEE", false)]
    [InlineData("TECHNICIAN", false)]
    [InlineData(null, false)]
    public void PaymentRefundPermission_AllowsOnlyManagerAndAdmin(string? profile, bool expected) =>
        Assert.Equal(expected, PaymentRefundPermission.IsAllowedProfile(profile));

    [Fact]
    public void CreateValidator_AcceptsValidServiceOrderRefund()
    {
        var errors = new PaymentRefundValidator().Validate(new CreatePaymentRefundCommand(
            "SERVICE_ORDER",
            12,
            34,
            [new PaymentRefundAllocationRequest(56, 10m)],
            "Customer requested refund after failed repair.",
            Credentials(),
            Guid.NewGuid()));

        Assert.Empty(errors);
    }

    [Fact]
    public void CreateValidator_RejectsDuplicateOriginalAllocationsAndMissingReason()
    {
        var errors = new PaymentRefundValidator().Validate(new CreatePaymentRefundCommand(
            "SALE",
            12,
            34,
            [
                new PaymentRefundAllocationRequest(56, 10m),
                new PaymentRefundAllocationRequest(56, 5m)
            ],
            " ",
            Credentials(),
            Guid.NewGuid()));

        Assert.Contains(errors, error => error.Code == "duplicate_original_allocation");
        Assert.Contains(errors, error => error.Field == "Reason");
    }

    [Fact]
    public void SettleValidator_RequiresExactlyOneActualPayoutPerAllocation()
    {
        var errors = new PaymentRefundValidator().Validate(new SettlePaymentRefundCommand(
            12,
            [
                new SettlePaymentRefundAllocationRequest(1, null, null, null),
                new SettlePaymentRefundAllocationRequest(2, 10m, 10m, null),
                new SettlePaymentRefundAllocationRequest(3, 0m, null, null)
            ],
            Credentials(),
            Guid.NewGuid()));

        Assert.Equal(3, errors.Count(error => error.Code == "one_payout_amount_required" || error.Code == "invalid_amount"));
    }

    [Fact]
    public async Task Handler_UsesFreshManagerChallengeForBothRefundStages()
    {
        var validator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new PaymentRefundCommandHandler(
            new PaymentRefundValidator(),
            validator,
            repository,
            new TestShopSession(7, 8));

        var create = await handler.CreatePendingAsync(new CreatePaymentRefundCommand(
            "SERVICE_DEPOSIT",
            12,
            34,
            [new PaymentRefundAllocationRequest(56, 10m)],
            "Unused deposit balance refund.",
            Credentials(),
            Guid.NewGuid()));
        Assert.Equal("PENDING", create.Status);
        Assert.Equal(EmployeeProtectedOperation.PaymentRefundCreate, validator.Operation);
        Assert.Equal(91, repository.CreateActor!.EmployeeId);

        var settle = await handler.SettleAsync(new SettlePaymentRefundCommand(
            99,
            [new SettlePaymentRefundAllocationRequest(100, 10m, null, null)],
            Credentials(),
            Guid.NewGuid()));
        Assert.Equal("SETTLED", settle.Status);
        Assert.Equal(EmployeeProtectedOperation.PaymentRefundSettle, validator.Operation);
        Assert.Equal(91, repository.SettleActor!.EmployeeId);
    }

    [Fact]
    public async Task Handler_UsesFreshManagerChallengeToVoidPendingRefund()
    {
        var validator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new PaymentRefundCommandHandler(
            new PaymentRefundValidator(),
            validator,
            repository,
            new TestShopSession(7, 8));

        var result = await handler.VoidPendingAsync(new VoidPaymentRefundCommand(
            99, "Terminal declined the refund.", Credentials(), Guid.NewGuid()));

        Assert.Equal("VOIDED", result.Status);
        Assert.Equal(EmployeeProtectedOperation.PaymentRefundVoid, validator.Operation);
        Assert.Equal(91, repository.VoidActor!.EmployeeId);
    }

    private static EmployeeCredentialChallenge Credentials() => new("manager", "password123");

    private sealed class TestShopSession(long companyId, long shopId) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }

    private sealed class CapturingEmployeeValidator : IEmployeeCredentialChallengeValidator
    {
        public EmployeeProtectedOperation? Operation { get; private set; }

        public Task<ValidatedEmployee> ValidateAsync(
            EmployeeCredentialChallenge challenge,
            long companyId,
            EmployeeProtectedOperation operation,
            CancellationToken cancellationToken = default)
        {
            Operation = operation;
            return Task.FromResult(new ValidatedEmployee(91, "Refund Manager", "MANAGER"));
        }
    }

    private sealed class CapturingRepository : IPaymentRefundRepository
    {
        public ValidatedEmployee? CreateActor { get; private set; }
        public ValidatedEmployee? SettleActor { get; private set; }
        public ValidatedEmployee? VoidActor { get; private set; }

        public Task<PaymentRefundDto> CreatePendingAsync(
            CreatePaymentRefundCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            CreateActor = actor;
            return Task.FromResult(Summary("101", "PENDING"));
        }

        public Task<PaymentRefundDto> SettleAsync(
            SettlePaymentRefundCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            SettleActor = actor;
            return Task.FromResult(Summary("101", "SETTLED"));
        }

        public Task<PaymentRefundDto> VoidPendingAsync(
            VoidPaymentRefundCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            VoidActor = actor;
            return Task.FromResult(Summary("101", "VOIDED"));
        }

        private static PaymentRefundDto Summary(string id, string status) => new(
            id, "SERVICE_DEPOSIT", "12", "34", "DEPOSIT_REFUND", status, 10m, "EUR",
            "Test refund", DateTime.UtcNow, status == "SETTLED" ? DateTime.UtcNow : null, []);
    }
}
