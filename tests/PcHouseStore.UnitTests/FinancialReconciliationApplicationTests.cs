using PcHouseStore.Application.Finance.Reconciliation;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.UnitTests;

public sealed class FinancialReconciliationApplicationTests
{
    [Theory]
    [InlineData("MANAGER")]
    [InlineData("ADMIN")]
    public void Permission_AllowsOnlyPrivilegedProfiles(string profile) =>
        Assert.True(FinancialReconciliationPermission.IsAllowedProfile(profile));

    [Theory]
    [InlineData("EMPLOYEE")]
    [InlineData("TECHNICIAN")]
    [InlineData("CUSTOMER")]
    [InlineData(null)]
    public void Permission_RejectsNonPrivilegedProfiles(string? profile) =>
        Assert.False(FinancialReconciliationPermission.IsAllowedProfile(profile));

    [Fact]
    public async Task Handler_ValidatesFreshCredentialsForTheAuthenticatedCompany()
    {
        var validator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new FinancialReconciliationCommandHandler(
            validator,
            new TestShopSession(71, 82),
            repository);
        var command = new RunServiceOrderBalanceReconciliationCommand(
            new EmployeeCredentialChallenge("manager", "secret"));

        var result = await handler.RunServiceOrderBalanceCheckAsync(command);

        Assert.True(validator.Called);
        Assert.Equal(71, validator.CompanyId);
        Assert.Equal(EmployeeProtectedOperation.FinancialReconciliationRun, validator.Operation);
        Assert.Equal(91, repository.Actor!.EmployeeId);
        Assert.Equal("MANAGER", repository.Actor.Profile);
        Assert.Equal("PASSED", result.Status);
        Assert.Equal(1, repository.CallCount);
    }

    [Fact]
    public async Task Handler_RejectsMissingCredentialsBeforeCallingValidatorOrRepository()
    {
        var validator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new FinancialReconciliationCommandHandler(
            validator,
            new TestShopSession(71, 82),
            repository);

        var exception = await Assert.ThrowsAsync<FinancialReconciliationException>(() =>
            handler.RunServiceOrderBalanceCheckAsync(new RunServiceOrderBalanceReconciliationCommand(null)));

        Assert.Equal("employee_credentials_required", exception.Code);
        Assert.Equal(400, exception.StatusCode);
        Assert.False(validator.Called);
        Assert.Equal(0, repository.CallCount);
    }

    [Fact]
    public async Task Handler_RejectsMissingShopSessionBeforeCredentialValidation()
    {
        var validator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new FinancialReconciliationCommandHandler(
            validator,
            new TestShopSession(71, 0),
            repository);

        var exception = await Assert.ThrowsAsync<FinancialReconciliationException>(() =>
            handler.RunServiceOrderBalanceCheckAsync(
                new RunServiceOrderBalanceReconciliationCommand(
                    new EmployeeCredentialChallenge("manager", "secret"))));

        Assert.Equal("shop_session_required", exception.Code);
        Assert.Equal(401, exception.StatusCode);
        Assert.False(validator.Called);
        Assert.Equal(0, repository.CallCount);
    }

    [Fact]
    public async Task Handler_TranslatesCredentialFailureAndDoesNotRunReconciliation()
    {
        var validator = new CapturingEmployeeValidator
        {
            Failure = new EmployeeCredentialChallengeException(
                "employee_profile_not_authorized",
                "MANAGER or ADMIN credentials are required.",
                403)
        };
        var repository = new CapturingRepository();
        var handler = new FinancialReconciliationCommandHandler(
            validator,
            new TestShopSession(71, 82),
            repository);

        var exception = await Assert.ThrowsAsync<FinancialReconciliationException>(() =>
            handler.RunServiceOrderBalanceCheckAsync(
                new RunServiceOrderBalanceReconciliationCommand(
                    new EmployeeCredentialChallenge("employee", "secret"))));

        Assert.Equal("employee_profile_not_authorized", exception.Code);
        Assert.Equal(403, exception.StatusCode);
        Assert.Equal(0, repository.CallCount);
    }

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
        public EmployeeCredentialChallengeException? Failure { get; init; }

        public Task<ValidatedEmployee> ValidateAsync(
            EmployeeCredentialChallenge challenge,
            long companyId,
            EmployeeProtectedOperation operation,
            CancellationToken cancellationToken = default)
        {
            Called = true;
            CompanyId = companyId;
            Operation = operation;
            if (Failure is not null)
                throw Failure;

            return Task.FromResult(new ValidatedEmployee(91, "Verified Manager", "MANAGER"));
        }
    }

    private sealed class CapturingRepository : IFinancialReconciliationRepository
    {
        public int CallCount { get; private set; }
        public ValidatedEmployee? Actor { get; private set; }

        public Task<FinancialReconciliationRunDto> RunServiceOrderBalanceCheckAsync(
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            Actor = actor;
            var now = DateTime.UtcNow;
            return Task.FromResult(new FinancialReconciliationRunDto(
                1,
                DateOnly.FromDateTime(now),
                "MANUAL",
                "PASSED",
                now,
                now,
                0,
                []));
        }
    }
}
