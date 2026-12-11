using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.UnitTests;

public sealed class ServiceOrderCreationApplicationTests
{
    [Fact]
    public void Validator_RejectsMissingReferencesDuplicateFaultsAndInvalidIdempotencyKey()
    {
        var command = ValidCommand() with
        {
            CustomerId = 0,
            FaultIds = [3, 3],
            Lines = [],
            IdempotencyKey = Guid.Empty
        };

        var errors = new ServiceOrderCreationValidator().Validate(command);

        Assert.Contains(errors, error => error.Field == nameof(command.CustomerId));
        Assert.Contains(errors, error => error.Code == "duplicates_not_allowed");
        Assert.Contains(errors, error => error.Field == nameof(command.Lines));
        Assert.Contains(errors, error => error.Field == "Idempotency-Key");
    }

    [Fact]
    public async Task Handler_RevalidatesEmployeeCredentialsUsingCreationOperationBeforeRepository()
    {
        var validator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new ServiceOrderCreationCommandHandler(
            new ServiceOrderCreationValidator(), validator, repository,
            new TestShopSession(71, 82));
        var command = ValidCommand() with
        {
            DeviceId = null,
            InitialNote = "  initial note  ",
            NewDevice = new NewServiceOrderDevice(" Brand ", " Model ", " Serial ")
        };

        var result = await handler.HandleAsync(command);

        Assert.Equal(EmployeeProtectedOperation.ServiceOrderCreate, validator.Operation);
        Assert.Equal(71, validator.CompanyId);
        Assert.Equal("initial note", repository.Command!.InitialNote);
        Assert.Equal("Brand", repository.Command.NewDevice!.Brand);
        Assert.Equal("Model", repository.Command.NewDevice.Model);
        Assert.Equal("Serial", repository.Command.NewDevice.SerialNumber);
        Assert.Equal(91, repository.Actor!.EmployeeId);
        Assert.Equal(201, result.StatusCode);
        Assert.Equal("1001", result.Resource.Id);
    }

    [Fact]
    public async Task Handler_RejectsInvalidRequestBeforeEmployeeValidationOrPersistence()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new ServiceOrderCreationCommandHandler(
            new ServiceOrderCreationValidator(), employeeValidator, repository,
            new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<ServiceOrderCreationException>(() =>
            handler.HandleAsync(ValidCommand() with { FaultIds = [] }));

        Assert.Equal(400, exception.StatusCode);
        Assert.False(employeeValidator.Called);
        Assert.Null(repository.Command);
    }

    private static CreateServiceOrderCommand ValidCommand() => new(
        10,
        20,
        null,
        [30],
        [new ServiceOrderCreationLine(40, 1)],
        null,
        null,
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

    private sealed class CapturingRepository : IServiceOrderCreationRepository
    {
        public CreateServiceOrderCommand? Command { get; private set; }
        public ValidatedEmployee? Actor { get; private set; }

        public Task<ServiceOrderCreationResult> CreateAsync(
            CreateServiceOrderCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            Command = command;
            Actor = actor;
            var dto = new ServiceOrderCreatedDto("1001", 1, "CREATED", null, DateTime.UtcNow,
                new ServiceOrderCreatedCustomer("10", "Customer", "+353000000000"),
                new ServiceOrderCreatedDevice("20", "Brand", "Model", "Serial"), [], [], null, 0m, 0m, []);
            return Task.FromResult(new ServiceOrderCreationResult(201, dto));
        }
    }
}
