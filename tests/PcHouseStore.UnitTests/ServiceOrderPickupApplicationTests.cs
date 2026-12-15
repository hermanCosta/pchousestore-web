using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;
using PcHouseStore.Application.ServiceOrders.Pickup;

namespace PcHouseStore.UnitTests;

public sealed class ServiceOrderPickupApplicationTests
{
    [Theory]
    [InlineData("EMPLOYEE")]
    [InlineData("MANAGER")]
    [InlineData("ADMIN")]
    public void Permission_AllowsOperationalProfiles(string profile) =>
        Assert.True(ServiceOrderPickupPermission.IsAllowedProfile(profile));

    [Theory]
    [InlineData("TECHNICIAN")]
    [InlineData("CUSTOMER")]
    [InlineData(null)]
    public void Permission_RejectsOtherProfiles(string? profile) =>
        Assert.False(ServiceOrderPickupPermission.IsAllowedProfile(profile));

    [Fact]
    public async Task Handler_ValidatesFreshPickupCredentialsAndUsesShopSessionScope()
    {
        var validator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new ServiceOrderPickupCommandHandler(validator, repository, new TestShopSession(71, 82));
        var key = Guid.NewGuid();
        var command = new PickUpServiceOrderCommand(
            123,
            [new ServiceOrderPickupPartUsage(501, 2), new ServiceOrderPickupPartUsage(502, 0)],
            new EmployeeCredentialChallenge("employee", "secret"),
            key);

        var result = await handler.HandleAsync(command);

        Assert.True(validator.Called);
        Assert.Equal(71, validator.CompanyId);
        Assert.Equal(EmployeeProtectedOperation.ServiceOrderPickup, validator.Operation);
        Assert.Equal(123, repository.Command!.ServiceOrderId);
        Assert.Equal(key, repository.Command.IdempotencyKey);
        Assert.Equal(2, repository.Command.PartUsage[0].UsedQuantity);
        Assert.Equal(91, repository.Actor!.EmployeeId);
        Assert.Equal("PICKED", result.Status);
    }

    [Fact]
    public async Task Handler_RejectsMissingCredentialsBeforeRepository()
    {
        var validator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new ServiceOrderPickupCommandHandler(validator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<ServiceOrderPickupException>(() =>
            handler.HandleAsync(new PickUpServiceOrderCommand(123, [], null, Guid.NewGuid())));

        Assert.Equal(401, exception.StatusCode);
        Assert.False(validator.Called);
        Assert.Null(repository.Command);
    }

    [Fact]
    public async Task Handler_RejectsDuplicateReservationLinesBeforeCredentialValidation()
    {
        var validator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new ServiceOrderPickupCommandHandler(validator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<ServiceOrderPickupException>(() =>
            handler.HandleAsync(new PickUpServiceOrderCommand(
                123,
                [new ServiceOrderPickupPartUsage(501, 1), new ServiceOrderPickupPartUsage(501, 2)],
                new EmployeeCredentialChallenge("employee", "secret"),
                Guid.NewGuid())));

        Assert.Equal(400, exception.StatusCode);
        Assert.False(validator.Called);
        Assert.Null(repository.Command);
    }

    [Fact]
    public async Task Handler_RejectsNegativeUsageBeforeCredentialValidation()
    {
        var validator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new ServiceOrderPickupCommandHandler(validator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<ServiceOrderPickupException>(() =>
            handler.HandleAsync(new PickUpServiceOrderCommand(
                123,
                [new ServiceOrderPickupPartUsage(501, -1)],
                new EmployeeCredentialChallenge("employee", "secret"),
                Guid.NewGuid())));

        Assert.Equal(400, exception.StatusCode);
        Assert.False(validator.Called);
        Assert.Null(repository.Command);
    }

    [Fact]
    public async Task Handler_RejectsEmptyIdempotencyKeyBeforeCredentialValidation()
    {
        var validator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new ServiceOrderPickupCommandHandler(validator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<ServiceOrderPickupException>(() =>
            handler.HandleAsync(new PickUpServiceOrderCommand(
                123, [], new EmployeeCredentialChallenge("employee", "secret"), Guid.Empty)));

        Assert.Equal(400, exception.StatusCode);
        Assert.False(validator.Called);
        Assert.Null(repository.Command);
    }

    [Fact]
    public async Task Handler_TranslatesCredentialFailureAndDoesNotCallRepository()
    {
        var validator = new CapturingEmployeeValidator
        {
            Failure = new EmployeeCredentialChallengeException("invalid_employee_credentials", "Invalid credentials.", 401)
        };
        var repository = new CapturingRepository();
        var handler = new ServiceOrderPickupCommandHandler(validator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<ServiceOrderPickupException>(() =>
            handler.HandleAsync(new PickUpServiceOrderCommand(
                123, [], new EmployeeCredentialChallenge("employee", "wrong"), Guid.NewGuid())));

        Assert.Equal("invalid_employee_credentials", exception.Code);
        Assert.Equal(401, exception.StatusCode);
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

    private sealed class CapturingRepository : IServiceOrderPickupRepository
    {
        public PickUpServiceOrderCommand? Command { get; private set; }
        public ValidatedEmployee? Actor { get; private set; }

        public Task<ServiceOrderPickupResponse> PickUpAsync(
            PickUpServiceOrderCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            Command = command;
            Actor = actor;
            return Task.FromResult(new ServiceOrderPickupResponse(
                command.ServiceOrderId.ToString(), 14, "NOT_FIXED", "PICKED", "NOT_FIXED",
                DateTime.UtcNow, actor.EmployeeNameSnapshot, []));
        }
    }
}
