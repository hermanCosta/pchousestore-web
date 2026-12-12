using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;
using PcHouseStore.Application.ServiceOrders.MarkNotFixed;

namespace PcHouseStore.UnitTests;

public sealed class ServiceOrderMarkNotFixedApplicationTests
{
    [Theory]
    [InlineData("EMPLOYEE")]
    [InlineData("MANAGER")]
    [InlineData("ADMIN")]
    public void Permission_AllowsOperationalProfiles(string profile) =>
        Assert.True(ServiceOrderMarkNotFixedPermission.IsAllowedProfile(profile));

    [Theory]
    [InlineData("TECHNICIAN")]
    [InlineData("CUSTOMER")]
    [InlineData(null)]
    public void Permission_RejectsOtherProfiles(string? profile) =>
        Assert.False(ServiceOrderMarkNotFixedPermission.IsAllowedProfile(profile));

    [Fact]
    public async Task Handler_ValidatesFreshCredentialsBeforeCallingRepository()
    {
        var validator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new MarkServiceOrderNotFixedCommandHandler(validator, repository, new TestShopSession(71, 82));
        var command = new MarkServiceOrderNotFixedCommand(123, new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid());

        var result = await handler.HandleAsync(command);

        Assert.True(validator.Called);
        Assert.Equal(71, validator.CompanyId);
        Assert.Equal(EmployeeProtectedOperation.ServiceOrderMarkNotFixed, validator.Operation);
        Assert.Equal(123, repository.Command!.ServiceOrderId);
        Assert.Equal(91, repository.Actor!.EmployeeId);
        Assert.Equal(200, result.StatusCode);
        Assert.Equal("NOT_FIXED", result.Resource.Status);
        Assert.Equal("NOT_FIXED", result.Resource.TechnicalOutcome);
    }

    [Fact]
    public async Task Handler_RejectsMissingCredentialsBeforeRepository()
    {
        var validator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new MarkServiceOrderNotFixedCommandHandler(validator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<ServiceOrderMarkNotFixedException>(() =>
            handler.HandleAsync(new MarkServiceOrderNotFixedCommand(123, null, Guid.NewGuid())));

        Assert.Equal(401, exception.StatusCode);
        Assert.False(validator.Called);
        Assert.Null(repository.Command);
    }

    [Fact]
    public async Task Handler_RejectsInvalidOrderIdBeforeCredentialValidation()
    {
        var validator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new MarkServiceOrderNotFixedCommandHandler(validator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<ServiceOrderMarkNotFixedException>(() =>
            handler.HandleAsync(new MarkServiceOrderNotFixedCommand(0, new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid())));

        Assert.Equal(400, exception.StatusCode);
        Assert.False(validator.Called);
        Assert.Null(repository.Command);
    }

    [Fact]
    public async Task Handler_RejectsEmptyIdempotencyKeyBeforeCredentialValidation()
    {
        var validator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new MarkServiceOrderNotFixedCommandHandler(validator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<ServiceOrderMarkNotFixedException>(() =>
            handler.HandleAsync(new MarkServiceOrderNotFixedCommand(123, new EmployeeCredentialChallenge("employee", "secret"), Guid.Empty)));

        Assert.Equal(400, exception.StatusCode);
        Assert.False(validator.Called);
        Assert.Null(repository.Command);
    }

    [Fact]
    public async Task Handler_TranslatesCredentialChallengeFailureAndDoesNotCallRepository()
    {
        var validator = new CapturingEmployeeValidator
        {
            Failure = new EmployeeCredentialChallengeException("invalid_employee_credentials", "Invalid credentials.", 401)
        };
        var repository = new CapturingRepository();
        var handler = new MarkServiceOrderNotFixedCommandHandler(validator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<ServiceOrderMarkNotFixedException>(() =>
            handler.HandleAsync(new MarkServiceOrderNotFixedCommand(123, new EmployeeCredentialChallenge("employee", "wrong"), Guid.NewGuid())));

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

    private sealed class CapturingRepository : IServiceOrderMarkNotFixedRepository
    {
        public MarkServiceOrderNotFixedCommand? Command { get; private set; }
        public ValidatedEmployee? Actor { get; private set; }

        public Task<ServiceOrderMarkNotFixedResult> MarkNotFixedAsync(
            MarkServiceOrderNotFixedCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            Command = command;
            Actor = actor;
            var dto = new ServiceOrderMarkedNotFixedDto(
                command.ServiceOrderId.ToString(), "NOT_FIXED", "NOT_FIXED", DateTime.UtcNow, actor.EmployeeNameSnapshot);
            return Task.FromResult(new ServiceOrderMarkNotFixedResult(200, dto));
        }
    }
}
