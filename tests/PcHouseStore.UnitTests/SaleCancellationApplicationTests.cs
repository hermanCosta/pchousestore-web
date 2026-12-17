using PcHouseStore.Application.Sales.Cancellation;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.UnitTests;

public sealed class SaleCancellationApplicationTests
{
    [Theory]
    [InlineData("EMPLOYEE")]
    [InlineData("MANAGER")]
    [InlineData("ADMIN")]
    public void Permission_AllowsEveryApprovedEmployeeProfile(string profile)
    {
        Assert.True(SaleCancellationPermission.IsAllowedProfile(profile));
    }

    [Fact]
    public void Permission_RejectsUnsupportedProfile()
    {
        Assert.False(SaleCancellationPermission.IsAllowedProfile("TECHNICIAN"));
    }

    [Fact]
    public void Validator_RequiresPositiveSaleIdReasonEmployeeCredentialsAndIdempotencyKey()
    {
        var errors = new SaleCancellationValidator().Validate(
            new CancelSaleCommand(0, " ", null, Guid.Empty));

        Assert.Contains(errors, error => error.Field == "SaleId");
        Assert.Contains(errors, error => error.Field == "reason");
        Assert.Contains(errors, error => error.Field == "EmployeeCredentials");
        Assert.Contains(errors, error => error.Field == "Idempotency-Key");
    }

    [Fact]
    public async Task Handler_ValidatesEmployeeForSaleCancellationBeforeRepository()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new SaleCancellationCommandHandler(
            new SaleCancellationValidator(), employeeValidator, repository, new TestShopSession(71, 82));

        var result = await handler.HandleAsync(ValidCommand());

        Assert.Equal(EmployeeProtectedOperation.SaleCancellation, employeeValidator.Operation);
        Assert.Equal(71, employeeValidator.CompanyId);
        Assert.Equal(91, repository.Actor!.EmployeeId);
        Assert.Equal("1001", result.SaleId);
        Assert.Equal("CANCELLED", result.Status);
        Assert.Equal("Customer changed mind", repository.Command!.Reason);
    }

    [Fact]
    public async Task Handler_RejectsInvalidRequestBeforeCredentialValidationOrPersistence()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new SaleCancellationCommandHandler(
            new SaleCancellationValidator(), employeeValidator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<SaleCancellationException>(() =>
            handler.HandleAsync(ValidCommand() with { Reason = "no" }));

        Assert.Equal(400, exception.StatusCode);
        Assert.False(employeeValidator.Called);
        Assert.Null(repository.Command);
    }

    [Fact]
    public async Task Handler_MapsEmployeeChallengeFailuresToSaleCancellationErrors()
    {
        var employeeValidator = new CapturingEmployeeValidator
        {
            Failure = new EmployeeCredentialChallengeException(
                "invalid_employee_credentials", "Employee credentials are invalid.", 401)
        };
        var repository = new CapturingRepository();
        var handler = new SaleCancellationCommandHandler(
            new SaleCancellationValidator(), employeeValidator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<SaleCancellationException>(() =>
            handler.HandleAsync(ValidCommand()));

        Assert.Equal(401, exception.StatusCode);
        Assert.Equal("invalid_employee_credentials", exception.Code);
        Assert.Null(repository.Command);
    }

    private static CancelSaleCommand ValidCommand() => new(
        1001,
        "Customer changed mind",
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
            return Task.FromResult(new ValidatedEmployee(91, "Cancellation Employee", "EMPLOYEE"));
        }
    }

    private sealed class CapturingRepository : ISaleCancellationRepository
    {
        public CancelSaleCommand? Command { get; private set; }
        public ValidatedEmployee? Actor { get; private set; }

        public Task<SaleCancellationDto> CancelAsync(
            CancelSaleCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            Command = command;
            Actor = actor;
            return Task.FromResult(new SaleCancellationDto(
                command.SaleId.ToString(), "CANCELLED", DateTime.UtcNow,
                actor.EmployeeId, actor.EmployeeNameSnapshot, command.Reason!, 3));
        }
    }
}
