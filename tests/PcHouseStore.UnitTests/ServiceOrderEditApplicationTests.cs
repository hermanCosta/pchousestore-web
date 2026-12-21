using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;
using PcHouseStore.Application.ServiceOrders.Edit;

namespace PcHouseStore.UnitTests;

public sealed class ServiceOrderEditApplicationTests
{
    [Theory]
    [InlineData("EMPLOYEE")]
    [InlineData("MANAGER")]
    [InlineData("ADMIN")]
    public void Permission_AllowsOperationalProfiles(string profile) =>
        Assert.True(ServiceOrderEditPermission.IsAllowedProfile(profile));

    [Theory]
    [InlineData("TECHNICIAN")]
    [InlineData("CUSTOMER")]
    [InlineData(null)]
    public void Permission_RejectsOtherProfiles(string? profile) =>
        Assert.False(ServiceOrderEditPermission.IsAllowedProfile(profile));

    [Fact]
    public void Validator_AcceptsCompleteEditRequest()
    {
        var validator = new ServiceOrderEditValidator();

        var errors = validator.Validate(ValidCommand());

        Assert.Empty(errors);
    }

    [Fact]
    public void Validator_RejectsMissingOrConflictingDeviceSelection()
    {
        var validator = new ServiceOrderEditValidator();
        var command = ValidCommand() with
        {
            DeviceId = null,
            NewDeviceBrand = " ",
            NewDeviceModel = "Model",
            NewDeviceSerialNumber = "Serial"
        };

        var errors = validator.Validate(command);

        Assert.Contains(errors, error => error.Field == "newDevice" && error.Code == "required_fields");
    }

    [Fact]
    public void Validator_RejectsDuplicateFaultsAndLineIdentifiers()
    {
        var validator = new ServiceOrderEditValidator();
        var command = ValidCommand() with
        {
            FaultIds = [10, 10],
            Lines =
            [
                new EditServiceOrderLine(21, 30, 1, 10m, 0m),
                new EditServiceOrderLine(21, 31, 1, 5m, 0m)
            ]
        };

        var errors = validator.Validate(command);

        Assert.Contains(errors, error => error.Field == nameof(command.FaultIds) && error.Code == "duplicates_not_allowed");
        Assert.Contains(errors, error => error.Field == nameof(command.Lines) && error.Code == "duplicate_line_id");
    }

    [Fact]
    public async Task Handler_ValidatesFreshCredentialsAndPassesServerResolvedActor()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new ServiceOrderEditCommandHandler(
            new ServiceOrderEditValidator(), employeeValidator, repository, new TestShopSession(71, 82));

        var result = await handler.HandleAsync(ValidCommand());

        Assert.True(employeeValidator.Called);
        Assert.Equal(71, employeeValidator.CompanyId);
        Assert.Equal(EmployeeProtectedOperation.ServiceOrderEdit, employeeValidator.Operation);
        Assert.Equal(123, repository.Command!.ServiceOrderId);
        Assert.Equal(91, repository.Actor!.EmployeeId);
        Assert.Equal(200, result.StatusCode);
    }

    [Fact]
    public async Task Handler_RejectsMissingCredentialsBeforeRepository()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new ServiceOrderEditCommandHandler(
            new ServiceOrderEditValidator(), employeeValidator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<ServiceOrderEditException>(() =>
            handler.HandleAsync(ValidCommand() with { EmployeeCredentials = null }));

        Assert.Equal(401, exception.StatusCode);
        Assert.False(employeeValidator.Called);
        Assert.Null(repository.Command);
    }

    [Fact]
    public async Task Handler_TranslatesEmployeeCredentialFailure()
    {
        var employeeValidator = new CapturingEmployeeValidator
        {
            Failure = new EmployeeCredentialChallengeException("invalid_employee_credentials", "Invalid credentials.", 401)
        };
        var repository = new CapturingRepository();
        var handler = new ServiceOrderEditCommandHandler(
            new ServiceOrderEditValidator(), employeeValidator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<ServiceOrderEditException>(() => handler.HandleAsync(ValidCommand()));

        Assert.Equal("invalid_employee_credentials", exception.Code);
        Assert.Equal(401, exception.StatusCode);
        Assert.Null(repository.Command);
    }

    private static EditServiceOrderCommand ValidCommand() => new(
        123, 7, null, null, null, [10],
        [new EditServiceOrderLine(21, 30, 1, 10m, 0m)],
        0, null, new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid());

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

    private sealed class CapturingRepository : IServiceOrderEditRepository
    {
        public EditServiceOrderCommand? Command { get; private set; }
        public ValidatedEmployee? Actor { get; private set; }

        public Task<ServiceOrderEditResult> EditAsync(
            EditServiceOrderCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            Command = command;
            Actor = actor;
            var response = new ServiceOrderEditedDto(
                command.ServiceOrderId.ToString(), 45, "IN_PROGRESS", DateTime.UtcNow,
                actor.EmployeeNameSnapshot, 10m, 10m);
            return Task.FromResult(new ServiceOrderEditResult(200, response));
        }
    }
}
