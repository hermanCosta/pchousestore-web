using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Cancellation;

namespace PcHouseStore.UnitTests;

public sealed class ServiceOrderCancellationApplicationTests
{
    [Fact]
    public async Task Handler_ValidatesFreshManagerCredentialsAndDelegatesToRepository()
    {
        var validator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new ServiceOrderCancellationCommandHandler(
            validator, repository, new TestShopSession(71, 82));
        var command = new CancelServiceOrderCommand(
            123, new EmployeeCredentialChallenge("manager", "secret"), Guid.NewGuid());

        var result = await handler.HandleAsync(command);

        Assert.Equal(71, validator.CompanyId);
        Assert.Equal(EmployeeProtectedOperation.ServiceOrderCancel, validator.Operation);
        Assert.Equal(123, repository.Command!.ServiceOrderId);
        Assert.Equal(91, repository.Actor!.EmployeeId);
        Assert.Equal(200, result.StatusCode);
        Assert.Equal("CANCELLED", result.Resource.Status);
    }

    [Fact]
    public async Task Handler_RejectsEmployeeProfile()
    {
        var validator = new CapturingEmployeeValidator { Profile = "EMPLOYEE" };
        var repository = new CapturingRepository();
        var handler = new ServiceOrderCancellationCommandHandler(
            validator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<ServiceOrderCancellationException>(() =>
            handler.HandleAsync(new CancelServiceOrderCommand(
                123, new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid())));

        Assert.Equal(403, exception.StatusCode);
        Assert.Null(repository.Command);
    }

    [Fact]
    public async Task Handler_RejectsMissingCredentialsBeforeRepository()
    {
        var validator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new ServiceOrderCancellationCommandHandler(
            validator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<ServiceOrderCancellationException>(() =>
            handler.HandleAsync(new CancelServiceOrderCommand(123, null, Guid.NewGuid())));

        Assert.Equal(401, exception.StatusCode);
        Assert.Null(repository.Command);
    }

    [Fact]
    public async Task Handler_RejectsInvalidIdempotencyKey()
    {
        var validator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new ServiceOrderCancellationCommandHandler(
            validator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<ServiceOrderCancellationException>(() =>
            handler.HandleAsync(new CancelServiceOrderCommand(
                123, new EmployeeCredentialChallenge("manager", "secret"), Guid.Empty)));

        Assert.Equal(400, exception.StatusCode);
        Assert.Null(repository.Command);
    }

    private sealed class TestShopSession(long companyId, long shopId) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }

    private sealed class CapturingEmployeeValidator : IEmployeeCredentialChallengeValidator
    {
        public long CompanyId { get; private set; }
        public EmployeeProtectedOperation Operation { get; private set; }
        public string Profile { get; init; } = "MANAGER";

        public Task<ValidatedEmployee> ValidateAsync(
            EmployeeCredentialChallenge challenge,
            long companyId,
            EmployeeProtectedOperation operation,
            CancellationToken cancellationToken = default)
        {
            CompanyId = companyId;
            Operation = operation;
            return Task.FromResult(new ValidatedEmployee(91, "Verified Manager", Profile));
        }
    }

    private sealed class CapturingRepository : IServiceOrderCancellationRepository
    {
        public CancelServiceOrderCommand? Command { get; private set; }
        public ValidatedEmployee? Actor { get; private set; }

        public Task<ServiceOrderCancellationResult> CancelAsync(
            CancelServiceOrderCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            Command = command;
            Actor = actor;
            return Task.FromResult(new ServiceOrderCancellationResult(
                200, new ServiceOrderCancelledDto(
                    command.ServiceOrderId.ToString(), "CANCELLED",
                    DateTime.UtcNow, actor.EmployeeNameSnapshot, 3)));
        }
    }
}
