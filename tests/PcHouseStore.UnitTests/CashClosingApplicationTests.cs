using PcHouseStore.Application.Finance.CashClosing;
using PcHouseStore.Application.Security;

namespace PcHouseStore.UnitTests;

public sealed class CashClosingApplicationTests
{
    [Theory]
    [InlineData("MANAGER", true)]
    [InlineData("ADMIN", true)]
    [InlineData("EMPLOYEE", false)]
    [InlineData("TECHNICIAN", false)]
    [InlineData(null, false)]
    public void DailyCashPermission_AllowsOnlyManagerAndAdmin(string? profile, bool expected) =>
        Assert.Equal(expected, DailyCashPermission.IsAllowedProfile(profile));

    [Theory]
    [InlineData("EMPLOYEE", true)]
    [InlineData("MANAGER", true)]
    [InlineData("ADMIN", true)]
    [InlineData("TECHNICIAN", false)]
    [InlineData(null, false)]
    public void CashMovementPermission_AllowsAllActiveEmployeeProfiles(string? profile, bool expected) =>
        Assert.Equal(expected, CashMovementPermission.IsAllowedProfile(profile));

    [Fact]
    public void OpenValidator_AcceptsZeroOpeningFloatAndRejectsInvalidMoney()
    {
        var validator = new CashClosingValidator();
        Assert.Empty(validator.Validate(new OpenDailyClosingCommand(0m, Credentials(), Guid.NewGuid())));
        var errors = validator.Validate(new OpenDailyClosingCommand(-0.01m, Credentials(), Guid.Empty));
        Assert.Contains(errors, error => error.Field == "OpeningFloat");
        Assert.Contains(errors, error => error.Field == "Idempotency-Key");
    }

    [Fact]
    public void CorrectionValidator_RequiresNonZeroSignedAmountAndReason()
    {
        var errors = new CashClosingValidator().Validate(new CreateDailyClosingCorrectionCommand(
            10,
            0m,
            " ",
            Credentials(),
            Guid.NewGuid()));

        Assert.Contains(errors, error => error.Field == "SignedAmount");
        Assert.Contains(errors, error => error.Field == "Reason");
    }

    [Fact]
    public void MovementValidator_RequiresSupportedTypePositiveAmountAndReason()
    {
        var errors = new CashClosingValidator().Validate(new RecordCashMovementCommand(
            "TRANSFER", 0m, " ", Credentials(), Guid.NewGuid()));

        Assert.Contains(errors, error => error.Field == "MovementType");
        Assert.Contains(errors, error => error.Field == "Amount");
        Assert.Contains(errors, error => error.Field == "Reason");
    }

    [Fact]
    public void CloseValidator_RejectsDuplicateAndUnsupportedDenominations()
    {
        var errors = new CashClosingValidator().Validate(new CloseDailyClosingCommand(
            [
                new CashCountDenomination(0.05m, 2),
                new CashCountDenomination(0.05m, 1),
                new CashCountDenomination(0.03m, 1)
            ],
            null,
            Credentials(),
            Guid.NewGuid()));

        Assert.Contains(errors, error => error.Code == "duplicate_denomination");
        Assert.Contains(errors, error => error.Code == "unsupported_denomination");
    }

    [Fact]
    public async Task Handler_ValidatesManagerForOpeningBeforeRepository()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new CashClosingCommandHandler(
            new CashClosingValidator(),
            employeeValidator,
            repository,
            new TestShopSession(71, 82));

        var result = await handler.OpenAsync(new OpenDailyClosingCommand(150m, Credentials(), Guid.NewGuid()));

        Assert.Equal(EmployeeProtectedOperation.DailyCashOpen, employeeValidator.Operation);
        Assert.Equal(71, employeeValidator.CompanyId);
        Assert.Equal(91, repository.OpenActor!.EmployeeId);
        Assert.Equal("101", result.Id);
    }

    [Fact]
    public async Task Handler_ValidatesManagerForMovementBeforeRepository()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new CashClosingCommandHandler(
            new CashClosingValidator(),
            employeeValidator,
            repository,
            new TestShopSession(71, 82));

        var result = await handler.RecordMovementAsync(new RecordCashMovementCommand(
            "CASH_IN", 20m, "Float top-up", Credentials(), Guid.NewGuid()));

        Assert.Equal(EmployeeProtectedOperation.DailyCashMovement, employeeValidator.Operation);
        Assert.Equal(91, repository.MovementActor!.EmployeeId);
        Assert.Equal("201", result.Id);
    }

    [Fact]
    public async Task Handler_ValidatesManagerForClosingBeforeRepository()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new CashClosingCommandHandler(
            new CashClosingValidator(),
            employeeValidator,
            repository,
            new TestShopSession(71, 82));

        var result = await handler.CloseAsync(new CloseDailyClosingCommand(
            [new CashCountDenomination(10m, 2)],
            null,
            Credentials(),
            Guid.NewGuid()));

        Assert.Equal(EmployeeProtectedOperation.DailyCashClose, employeeValidator.Operation);
        Assert.Equal(91, repository.CloseActor!.EmployeeId);
        Assert.Equal("CLOSED", result.Status);
    }

    [Fact]
    public async Task Handler_ValidatesManagerForCorrectionBeforeRepository()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new CashClosingCommandHandler(
            new CashClosingValidator(),
            employeeValidator,
            repository,
            new TestShopSession(71, 82));

        var result = await handler.CreateCorrectionAsync(new CreateDailyClosingCorrectionCommand(
            101, -2m, "Documented correction", Credentials(), Guid.NewGuid()));

        Assert.Equal(EmployeeProtectedOperation.DailyCashCorrection, employeeValidator.Operation);
        Assert.Equal(91, repository.CorrectionActor!.EmployeeId);
        Assert.Equal(-2m, result.SignedAmount);
    }

    private static EmployeeCredentialChallenge Credentials() => new("manager", "password123");

    private sealed class TestShopSession(long companyId, long shopId) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }

    private sealed class CapturingEmployeeValidator : IEmployeeCredentialChallengeValidator
    {
        public EmployeeProtectedOperation? Operation { get; private set; }
        public long CompanyId { get; private set; }

        public Task<ValidatedEmployee> ValidateAsync(
            EmployeeCredentialChallenge challenge,
            long companyId,
            EmployeeProtectedOperation operation,
            CancellationToken cancellationToken = default)
        {
            Operation = operation;
            CompanyId = companyId;
            return Task.FromResult(new ValidatedEmployee(91, "Manager Example", "MANAGER"));
        }
    }

    private sealed class CapturingRepository : ICashClosingRepository
    {
        public ValidatedEmployee? OpenActor { get; private set; }
        public ValidatedEmployee? MovementActor { get; private set; }
        public ValidatedEmployee? CloseActor { get; private set; }
        public ValidatedEmployee? CorrectionActor { get; private set; }

        public Task<DailyClosingDto?> GetCurrentAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<DailyClosingDto?>(null);

        public Task<DailyClosingDto> OpenAsync(
            OpenDailyClosingCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            OpenActor = actor;
            return Task.FromResult(Summary("101", "OPEN"));
        }

        public Task<CashMovementDto> RecordMovementAsync(
            RecordCashMovementCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            MovementActor = actor;
            return Task.FromResult(new CashMovementDto(
                "201", "101", command.MovementType, command.Amount, command.Reason,
                DateTime.UtcNow, actor.EmployeeId, actor.EmployeeNameSnapshot));
        }

        public Task<DailyClosingDto> CloseAsync(
            CloseDailyClosingCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            CloseActor = actor;
            return Task.FromResult(Summary("101", "CLOSED"));
        }

        public Task<DailyClosingCorrectionDto> CreateCorrectionAsync(
            CreateDailyClosingCorrectionCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            CorrectionActor = actor;
            return Task.FromResult(new DailyClosingCorrectionDto(
                "301", command.DailyClosingId.ToString(), command.SignedAmount, command.Reason,
                DateTime.UtcNow, actor.EmployeeId));
        }

        private static DailyClosingDto Summary(string id, string status) => new(
            id, "2026-12-16", status, 150m, null, null, null, null,
            DateTime.UtcNow, 91, status == "CLOSED" ? DateTime.UtcNow : null,
            status == "CLOSED" ? 91 : null, [], []);
    }
}
