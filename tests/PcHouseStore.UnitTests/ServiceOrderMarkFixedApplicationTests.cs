using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;
using PcHouseStore.Application.ServiceOrders.MarkFixed;

namespace PcHouseStore.UnitTests;

public sealed class ServiceOrderMarkFixedApplicationTests
{
    [Fact]
    public async Task Handler_ValidatesFreshCredentialsAndDelegatesToRepository()
    {
        var validator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new MarkServiceOrderFixedCommandHandler(
            validator, repository, new TestShopSession(71, 82));
        var command = new MarkServiceOrderFixedCommand(
            123, new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid());

        var result = await handler.HandleAsync(command);

        Assert.True(validator.Called);
        Assert.Equal(71, validator.CompanyId);
        Assert.Equal(EmployeeProtectedOperation.ServiceOrderMarkFixed, validator.Operation);
        Assert.Equal(123, repository.Command!.ServiceOrderId);
        Assert.Equal(91, repository.Actor!.EmployeeId);
        Assert.Equal(200, result.StatusCode);
        Assert.Equal("FIXED", result.Resource.Status);
        Assert.Equal("FIXED", result.Resource.TechnicalOutcome);
    }

    [Fact]
    public async Task Handler_RejectsMissingCredentialsBeforeRepository()
    {
        var validator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new MarkServiceOrderFixedCommandHandler(
            validator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<ServiceOrderMarkFixedException>(() =>
            handler.HandleAsync(new MarkServiceOrderFixedCommand(123, null, Guid.NewGuid())));

        Assert.Equal(401, exception.StatusCode);
        Assert.False(validator.Called);
        Assert.Null(repository.Command);
    }

    [Fact]
    public async Task Handler_RejectsInvalidIdempotencyKeyBeforeCredentialValidation()
    {
        var validator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new MarkServiceOrderFixedCommandHandler(
            validator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<ServiceOrderMarkFixedException>(() =>
            handler.HandleAsync(new MarkServiceOrderFixedCommand(
                123, new EmployeeCredentialChallenge("employee", "secret"), Guid.Empty)));

        Assert.Equal(400, exception.StatusCode);
        Assert.False(validator.Called);
        Assert.Null(repository.Command);
    }

    [Fact]
    public async Task Handler_TranslatesCredentialFailureWithoutCallingRepository()
    {
        var validator = new CapturingEmployeeValidator
        {
            Failure = new EmployeeCredentialChallengeException(
                "employee_permission_denied", "The employee is not authorized.", 403)
        };
        var repository = new CapturingRepository();
        var handler = new MarkServiceOrderFixedCommandHandler(
            validator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<ServiceOrderMarkFixedException>(() =>
            handler.HandleAsync(new MarkServiceOrderFixedCommand(
                123, new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid())));

        Assert.Equal(403, exception.StatusCode);
        Assert.Null(repository.Command);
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
            if (Failure is not null) throw Failure;
            return Task.FromResult(new ValidatedEmployee(91, "Verified Employee", "EMPLOYEE"));
        }
    }

    private sealed class CapturingRepository : IServiceOrderMarkFixedRepository
    {
        public MarkServiceOrderFixedCommand? Command { get; private set; }
        public ValidatedEmployee? Actor { get; private set; }

        public Task<ServiceOrderMarkFixedResult> MarkFixedAsync(
            MarkServiceOrderFixedCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            Command = command;
            Actor = actor;
            return Task.FromResult(new ServiceOrderMarkFixedResult(
                200,
                new ServiceOrderMarkedFixedDto(
                    command.ServiceOrderId.ToString(), "FIXED", "FIXED",
                    DateTime.UtcNow, actor.EmployeeNameSnapshot)));
        }
    }
}
