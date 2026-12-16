using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Parts;

namespace PcHouseStore.UnitTests;

public sealed class ServicePartRequirementApplicationTests
{
    [Fact]
    public async Task Create_UsesFreshEmployeeCredentialsAndDoesNotReserveThroughRepositoryContract()
    {
        var validator = new CapturingValidator();
        var repository = new CapturingRepository();
        var handler = new ServicePartRequirementCommandHandler(validator, repository, new TestShopSession(71, 82));
        var command = new CreateServicePartRequirementCommand(
            123, 456, 3, true, new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid());

        var result = await handler.CreateAsync(command);

        Assert.Equal(EmployeeProtectedOperation.ServiceOrderPartStock, validator.Operation);
        Assert.Equal(71, validator.CompanyId);
        Assert.Equal(123, repository.CreateCommand!.ServiceOrderId);
        Assert.Equal(456, repository.CreateCommand.ServiceOrderItemId);
        Assert.Equal(3, repository.CreateCommand.RequiredQuantity);
        Assert.Equal(91, repository.Actor!.EmployeeId);
        Assert.Equal("OPEN", result.Status);
        Assert.Equal(0, result.CoveredQuantity);
        Assert.Equal(3, result.UncoveredQuantity);
    }

    [Fact]
    public async Task Update_UsesExplicitCommandAndPreservesNewRequirementValues()
    {
        var validator = new CapturingValidator();
        var repository = new CapturingRepository();
        var handler = new ServicePartRequirementCommandHandler(validator, repository, new TestShopSession(71, 82));
        var command = new UpdateServicePartRequirementCommand(
            123, 789, 5, false, new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid());

        await handler.UpdateAsync(command);

        Assert.Equal(789, repository.UpdateCommand!.RequirementId);
        Assert.Equal(5, repository.UpdateCommand.RequiredQuantity);
        Assert.False(repository.UpdateCommand.BlocksWork);
    }

    [Fact]
    public async Task Cancel_UsesExplicitCommand()
    {
        var validator = new CapturingValidator();
        var repository = new CapturingRepository();
        var handler = new ServicePartRequirementCommandHandler(validator, repository, new TestShopSession(71, 82));

        await handler.CancelAsync(new CancelServicePartRequirementCommand(
            123, 789, new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()));

        Assert.Equal(789, repository.CancelCommand!.RequirementId);
    }

    [Fact]
    public async Task Reserve_RequiresSeparateExplicitCommandAndPreservesRequestedQuantity()
    {
        var validator = new CapturingValidator();
        var repository = new CapturingRepository();
        var handler = new ServicePartRequirementCommandHandler(validator, repository, new TestShopSession(71, 82));
        var command = new ReserveServicePartCommand(
            123, 789, 2, new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid());

        await handler.ReserveAsync(command);

        Assert.Equal(789, repository.ReserveCommand!.RequirementId);
        Assert.Equal(2, repository.ReserveCommand.RequestedQuantity);
        Assert.Equal(EmployeeProtectedOperation.ServiceOrderPartStock, validator.Operation);
    }

    [Fact]
    public async Task Release_RequiresSeparateExplicitCommand()
    {
        var validator = new CapturingValidator();
        var repository = new CapturingRepository();
        var handler = new ServicePartRequirementCommandHandler(validator, repository, new TestShopSession(71, 82));

        await handler.ReleaseAsync(new ReleaseServicePartReservationCommand(
            123, 789, 1, new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid()));

        Assert.Equal(789, repository.ReleaseCommand!.RequirementId);
        Assert.Equal(1, repository.ReleaseCommand.Quantity);
    }

    [Fact]
    public async Task Consume_UsesFreshEmployeeCredentialsAndPreservesReservationLineAndQuantity()
    {
        var validator = new CapturingValidator();
        var repository = new CapturingRepository();
        var handler = new ServicePartRequirementCommandHandler(validator, repository, new TestShopSession(71, 82));
        var command = new ConsumeServicePartCommand(
            123, 789, 987, 2, new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid());

        await handler.ConsumeAsync(command);

        Assert.Equal(EmployeeProtectedOperation.ServiceOrderPartStock, validator.Operation);
        Assert.Equal(71, validator.CompanyId);
        Assert.Equal(789, repository.ConsumeCommand!.RequirementId);
        Assert.Equal(987, repository.ConsumeCommand.ReservationLineId);
        Assert.Equal(2, repository.ConsumeCommand.Quantity);
        Assert.Equal(91, repository.Actor!.EmployeeId);
    }

    [Fact]
    public async Task ReverseConsumption_RequiresFreshEmployeeCredentialsAndPreservesOriginalMovementReference()
    {
        var validator = new CapturingValidator();
        var repository = new CapturingRepository();
        var handler = new ServicePartRequirementCommandHandler(validator, repository, new TestShopSession(71, 82));
        var command = new ReverseServicePartConsumptionCommand(
            123, 789, 654, 2, "Wrong quantity entered", new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid());

        await handler.ReverseConsumptionAsync(command);

        Assert.Equal(EmployeeProtectedOperation.ServiceOrderPartStock, validator.Operation);
        Assert.Equal(71, validator.CompanyId);
        Assert.Equal(789, repository.ReversalCommand!.RequirementId);
        Assert.Equal(654, repository.ReversalCommand.OriginalConsumptionMovementId);
        Assert.Equal(2, repository.ReversalCommand.Quantity);
        Assert.Equal("Wrong quantity entered", repository.ReversalCommand.Reason);
        Assert.Equal(91, repository.Actor!.EmployeeId);
    }

    [Fact]
    public async Task ReverseConsumption_RejectsMissingReasonBeforeRepository()
    {
        var validator = new CapturingValidator();
        var repository = new CapturingRepository();
        var handler = new ServicePartRequirementCommandHandler(validator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<ServicePartRequirementException>(() =>
            handler.ReverseConsumptionAsync(new ReverseServicePartConsumptionCommand(
                123, 789, 654, 1, "  ", new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid())));

        Assert.Equal(400, exception.StatusCode);
        Assert.Null(repository.ReversalCommand);
    }

    [Fact]
    public async Task Reserve_RejectsMissingCredentialsBeforeRepository()
    {
        var validator = new CapturingValidator();
        var repository = new CapturingRepository();
        var handler = new ServicePartRequirementCommandHandler(validator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<ServicePartRequirementException>(() =>
            handler.ReserveAsync(new ReserveServicePartCommand(123, 789, 1, null, Guid.NewGuid())));

        Assert.Equal(401, exception.StatusCode);
        Assert.Null(repository.ReserveCommand);
        Assert.False(validator.Called);
    }

    private sealed class TestShopSession(long companyId, long shopId) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }

    private sealed class CapturingValidator : IEmployeeCredentialChallengeValidator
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
            return Task.FromResult(new ValidatedEmployee(91, "Verified Employee", "EMPLOYEE"));
        }
    }

    private sealed class CapturingRepository : IServicePartRequirementRepository
    {
        public CreateServicePartRequirementCommand? CreateCommand { get; private set; }
        public UpdateServicePartRequirementCommand? UpdateCommand { get; private set; }
        public CancelServicePartRequirementCommand? CancelCommand { get; private set; }
        public ReserveServicePartCommand? ReserveCommand { get; private set; }
        public ReleaseServicePartReservationCommand? ReleaseCommand { get; private set; }
        public ConsumeServicePartCommand? ConsumeCommand { get; private set; }
        public ReverseServicePartConsumptionCommand? ReversalCommand { get; private set; }
        public ValidatedEmployee? Actor { get; private set; }

        public Task<ServicePartRequirementResult> CreateAsync(
            CreateServicePartRequirementCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            CreateCommand = command;
            Actor = actor;
            return Task.FromResult(new ServicePartRequirementResult("10", "OPEN",
                command.RequiredQuantity, 0, command.RequiredQuantity));
        }

        public Task<ServicePartRequirementResult> UpdateAsync(
            UpdateServicePartRequirementCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            UpdateCommand = command;
            Actor = actor;
            return Task.FromResult(new ServicePartRequirementResult("10", "OPEN",
                command.RequiredQuantity, 0, command.RequiredQuantity));
        }

        public Task<ServicePartRequirementResult> CancelAsync(
            CancelServicePartRequirementCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            CancelCommand = command;
            Actor = actor;
            return Task.FromResult(new ServicePartRequirementResult("10", "CANCELLED", 3, 0, 3));
        }

        public Task<ServicePartRequirementResult> ReserveAsync(
            ReserveServicePartCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            ReserveCommand = command;
            Actor = actor;
            return Task.FromResult(new ServicePartRequirementResult("10", "PARTIALLY_RESERVED",
                3, 2, 1, ReservedQuantity: command.RequestedQuantity));
        }

        public Task<ServicePartRequirementResult> ReleaseAsync(
            ReleaseServicePartReservationCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            ReleaseCommand = command;
            Actor = actor;
            return Task.FromResult(new ServicePartRequirementResult("10", "OPEN",
                3, 0, 3, ReleasedQuantity: command.Quantity));
        }

        public Task<ServicePartRequirementResult> ConsumeAsync(
            ConsumeServicePartCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            ConsumeCommand = command;
            Actor = actor;
            return Task.FromResult(new ServicePartRequirementResult("10", "RESERVED",
                3, 3, 0, ConsumedQuantity: command.Quantity,
                ReservationLineId: command.ReservationLineId.ToString()));
        }

        public Task<ServicePartRequirementResult> ReverseConsumptionAsync(
            ReverseServicePartConsumptionCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            ReversalCommand = command;
            Actor = actor;
            return Task.FromResult(new ServicePartRequirementResult("10", "ACTIVE",
                3, 3, 0, ReversedQuantity: command.Quantity,
                OriginalConsumptionMovementId: command.OriginalConsumptionMovementId.ToString()));
        }
    }
}
