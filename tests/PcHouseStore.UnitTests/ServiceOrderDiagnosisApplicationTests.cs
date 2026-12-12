using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;
using PcHouseStore.Application.ServiceOrders.Diagnosis;

namespace PcHouseStore.UnitTests;

public sealed class ServiceOrderDiagnosisApplicationTests
{
    [Theory]
    [InlineData("EMPLOYEE")]
    [InlineData("MANAGER")]
    [InlineData("ADMIN")]
    public void Permission_AllowsOperationalProfiles(string profile) =>
        Assert.True(ServiceOrderDiagnosisPermission.IsAllowedProfile(profile));

    [Theory]
    [InlineData("TECHNICIAN")]
    [InlineData("CUSTOMER")]
    [InlineData(null)]
    public void Permission_RejectsOtherProfiles(string? profile) =>
        Assert.False(ServiceOrderDiagnosisPermission.IsAllowedProfile(profile));

    [Fact]
    public async Task Handler_TrimsDescriptionAndValidatesCredentialsOnEveryAttempt()
    {
        var validator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new ServiceOrderDiagnosisCommandHandler(validator, repository, new TestShopSession(71, 82));
        var key = Guid.NewGuid();

        var first = await handler.HandleAsync(new(123, new("EMP001", "secret"), "  HDD health is degraded.  ", key));
        var replayAttempt = await handler.HandleAsync(new(123, new("EMP001", "secret"), "HDD health is degraded.", key));

        Assert.Equal(2, validator.CallCount);
        Assert.Equal(2, repository.CallCount);
        Assert.Equal("HDD health is degraded.", repository.LastCommand!.Description);
        Assert.Equal(EmployeeProtectedOperation.ServiceOrderDiagnosis, validator.Operation);
        Assert.Equal(201, first.StatusCode);
        Assert.Equal(201, replayAttempt.StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Handler_RejectsEmptyDescription(string? description)
    {
        var validator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new ServiceOrderDiagnosisCommandHandler(validator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<ServiceOrderDiagnosisException>(() =>
            handler.HandleAsync(new(123, new("EMP001", "secret"), description, Guid.NewGuid())));

        Assert.Equal(422, exception.StatusCode);
        Assert.False(validator.Called);
        Assert.Equal(0, repository.CallCount);
    }

    [Fact]
    public async Task Handler_RejectsDescriptionLongerThanFiveThousandCharacters()
    {
        var handler = new ServiceOrderDiagnosisCommandHandler(
            new CapturingEmployeeValidator(), new CapturingRepository(), new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<ServiceOrderDiagnosisException>(() =>
            handler.HandleAsync(new(123, new("EMP001", "secret"), new string('x', 5001), Guid.NewGuid())));

        Assert.Equal(422, exception.StatusCode);
    }

    [Fact]
    public async Task Handler_RejectsInvalidCredentialsBeforeRepository()
    {
        var validator = new CapturingEmployeeValidator
        {
            Failure = new EmployeeCredentialChallengeException("invalid_employee_credentials", "Invalid credentials.", 401)
        };
        var repository = new CapturingRepository();
        var handler = new ServiceOrderDiagnosisCommandHandler(validator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<ServiceOrderDiagnosisException>(() =>
            handler.HandleAsync(new(123, new("EMP001", "wrong"), "Diagnosis", Guid.NewGuid())));

        Assert.Equal("invalid_employee_credentials", exception.Code);
        Assert.Equal(401, exception.StatusCode);
        Assert.Equal(0, repository.CallCount);
    }

    private sealed class TestShopSession(long companyId, long shopId) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }

    private sealed class CapturingEmployeeValidator : IEmployeeCredentialChallengeValidator
    {
        public int CallCount { get; private set; }
        public bool Called => CallCount > 0;
        public EmployeeProtectedOperation Operation { get; private set; }
        public EmployeeCredentialChallengeException? Failure { get; init; }

        public Task<ValidatedEmployee> ValidateAsync(
            EmployeeCredentialChallenge challenge,
            long companyId,
            EmployeeProtectedOperation operation,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            Operation = operation;
            if (Failure is not null) throw Failure;
            return Task.FromResult(new ValidatedEmployee(91, "Verified Employee", "EMPLOYEE"));
        }
    }

    private sealed class CapturingRepository : IServiceOrderDiagnosisRepository
    {
        public int CallCount { get; private set; }
        public RecordServiceOrderDiagnosisCommand? LastCommand { get; private set; }

        public Task<ServiceOrderDiagnosisResult> RecordAsync(
            RecordServiceOrderDiagnosisCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            LastCommand = command;
            var now = DateTime.UtcNow;
            var dto = new ServiceOrderDiagnosisDto(
                "10", command.ServiceOrderId.ToString(), "SERVICE_ORDER_DIAGNOSIS_RECORDED",
                command.Description!, now, new(actor.EmployeeId.ToString(), actor.EmployeeNameSnapshot),
                new("11", $"Diagnosis recorded by {actor.EmployeeNameSnapshot}.", now));
            return Task.FromResult(new ServiceOrderDiagnosisResult(201, dto));
        }
    }
}
