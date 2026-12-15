using PcHouseStore.Application.PartsToBuy;
using PcHouseStore.Application.Security;

namespace PcHouseStore.UnitTests;

public sealed class ManualPartsToBuyEntryApplicationTests
{
    [Fact]
    public async Task Create_RequiresFreshEmployeeChallengeAndUsesManualEntryPermission()
    {
        var validator = new CapturingValidator();
        var repository = new CapturingRepository();
        var handler = new ManualPartsToBuyEntryCommandHandler(
            validator, repository, new TestShopSession(71, 82));
        var command = new CreateManualPartsToBuyEntryCommand(
            null, "USB-C adapter", 2, ["https://parts.example/usb-c"],
            new EmployeeCredentialChallenge("employee", "secret"));

        await handler.CreateAsync(command);

        Assert.Equal(EmployeeProtectedOperation.PartsToBuyManualEntry, validator.Operation);
        Assert.Equal(71, validator.CompanyId);
        Assert.Equal(command, repository.CreateCommand);
        Assert.Equal(91, repository.Actor!.EmployeeId);
    }

    [Fact]
    public Task Update_RejectsMissingFreeTextDescription()
    {
        var validator = new CapturingValidator();
        var repository = new CapturingRepository();
        var handler = new ManualPartsToBuyEntryCommandHandler(
            validator, repository, new TestShopSession(71, 82));

        Action act = () => _ = handler.UpdateAsync(new UpdateManualPartsToBuyEntryCommand(
            10, null, " ", 1, null,
            new EmployeeCredentialChallenge("employee", "secret")));
        var exception = Assert.Throws<ManualPartsToBuyEntryException>(act);

        Assert.Equal(400, exception.StatusCode);
        Assert.Null(repository.UpdateCommand);
        Assert.False(validator.Called);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Delete_ValidatesEmployeeBeforeRemovingEntry()
    {
        var validator = new CapturingValidator();
        var repository = new CapturingRepository();
        var handler = new ManualPartsToBuyEntryCommandHandler(
            validator, repository, new TestShopSession(71, 82));

        await handler.DeleteAsync(new DeleteManualPartsToBuyEntryCommand(
            10, new EmployeeCredentialChallenge("employee", "secret")));

        Assert.True(repository.DeleteCalled);
        Assert.Equal(EmployeeProtectedOperation.PartsToBuyManualEntry, validator.Operation);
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

    private sealed class CapturingRepository : IManualPartsToBuyEntryRepository
    {
        public CreateManualPartsToBuyEntryCommand? CreateCommand { get; private set; }
        public UpdateManualPartsToBuyEntryCommand? UpdateCommand { get; private set; }
        public ValidatedEmployee? Actor { get; private set; }
        public bool DeleteCalled { get; private set; }

        public Task<ManualPartsToBuyEntryDto> CreateAsync(
            CreateManualPartsToBuyEntryCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            CreateCommand = command;
            Actor = actor;
            return Task.FromResult(new ManualPartsToBuyEntryDto(
                "1", null, null, command.Description, command.Quantity,
                command.ReferenceUrls ?? [], DateTime.UtcNow, DateTime.UtcNow));
        }

        public Task<ManualPartsToBuyEntryDto> UpdateAsync(
            UpdateManualPartsToBuyEntryCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            UpdateCommand = command;
            Actor = actor;
            return Task.FromResult(new ManualPartsToBuyEntryDto(
                command.EntryId.ToString(), command.ProductCatalogItemId?.ToString(), null,
                command.Description, command.Quantity, command.ReferenceUrls ?? [],
                DateTime.UtcNow, DateTime.UtcNow));
        }

        public Task DeleteAsync(
            DeleteManualPartsToBuyEntryCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            DeleteCalled = true;
            Actor = actor;
            return Task.CompletedTask;
        }
    }
}
