using PcHouseStore.Application.Sales.Delivery;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.UnitTests;

public sealed class SaleDeliveryApplicationTests
{
    [Fact]
    public void Validator_RequiresPositiveSaleIdEmployeeCredentialsAndIdempotencyKey()
    {
        var errors = new SaleDeliveryValidator().Validate(
            new RecordSaleDeliveryCommand(0, null, Guid.Empty));

        Assert.Contains(errors, error => error.Field == "SaleId");
        Assert.Contains(errors, error => error.Field == "EmployeeCredentials");
        Assert.Contains(errors, error => error.Field == "Idempotency-Key");
    }

    [Fact]
    public async Task Handler_ValidatesEmployeeForSaleDeliveryBeforeRepository()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new SaleDeliveryCommandHandler(
            new SaleDeliveryValidator(), employeeValidator, repository, new TestShopSession(71, 82));
        var command = ValidCommand();

        var result = await handler.HandleAsync(command);

        Assert.Equal(EmployeeProtectedOperation.SaleDelivery, employeeValidator.Operation);
        Assert.Equal(71, employeeValidator.CompanyId);
        Assert.Equal(91, repository.Actor!.EmployeeId);
        Assert.Equal("1001", result.SaleId);
        Assert.Equal("DELIVERED", result.Status);
    }

    [Fact]
    public async Task Handler_RejectsInvalidRequestBeforeCredentialValidationOrPersistence()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new SaleDeliveryCommandHandler(
            new SaleDeliveryValidator(), employeeValidator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<SaleDeliveryException>(() =>
            handler.HandleAsync(ValidCommand() with { IdempotencyKey = Guid.Empty }));

        Assert.Equal(400, exception.StatusCode);
        Assert.False(employeeValidator.Called);
        Assert.Null(repository.Command);
    }

    [Fact]
    public async Task Handler_MapsEmployeeChallengeFailuresToSaleDeliveryErrors()
    {
        var employeeValidator = new CapturingEmployeeValidator
        {
            Failure = new EmployeeCredentialChallengeException(
                "invalid_employee_credentials", "Employee credentials are invalid.", 401)
        };
        var repository = new CapturingRepository();
        var handler = new SaleDeliveryCommandHandler(
            new SaleDeliveryValidator(), employeeValidator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<SaleDeliveryException>(() =>
            handler.HandleAsync(ValidCommand()));

        Assert.Equal(401, exception.StatusCode);
        Assert.Equal("invalid_employee_credentials", exception.Code);
        Assert.Null(repository.Command);
    }

    private static RecordSaleDeliveryCommand ValidCommand() => new(
        1001,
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
            return Task.FromResult(new ValidatedEmployee(91, "Delivery Employee", "EMPLOYEE"));
        }
    }

    private sealed class CapturingRepository : ISaleDeliveryRepository
    {
        public RecordSaleDeliveryCommand? Command { get; private set; }
        public ValidatedEmployee? Actor { get; private set; }

        public Task<SaleDeliveryDto> DeliverAsync(
            RecordSaleDeliveryCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            Command = command;
            Actor = actor;
            return Task.FromResult(new SaleDeliveryDto(
                command.SaleId.ToString(), "DELIVERED", DateTime.UtcNow, actor.EmployeeId, actor.EmployeeNameSnapshot));
        }
    }
}
