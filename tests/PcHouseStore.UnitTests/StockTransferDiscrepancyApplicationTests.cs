using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;
using PcHouseStore.Application.Stock.Transfers;

namespace PcHouseStore.UnitTests;

public sealed class StockTransferDiscrepancyApplicationTests
{
    [Theory]
    [InlineData("SHORT", 5, 3)]
    [InlineData("OVERAGE", 3, 5)]
    [InlineData("DAMAGED", 5, 5)]
    [InlineData("OTHER", 0, 0)]
    public void Validator_AcceptsSupportedDiscrepancyQuantities(string type, int expected, int observed)
    {
        new StockTransferDiscrepancyValidator().Validate(ValidCommand() with
        {
            DiscrepancyType = type,
            ExpectedQuantity = expected,
            ObservedQuantity = observed
        });
    }

    [Theory]
    [InlineData("SHORT", 3, 3)]
    [InlineData("OVERAGE", 5, 5)]
    [InlineData("DAMAGED", 0, 2)]
    [InlineData("OTHER", -1, 0)]
    [InlineData("UNKNOWN", 1, 1)]
    public void Validator_RejectsInvalidDiscrepancyTypeOrQuantities(string type, int expected, int observed)
    {
        var exception = Assert.Throws<StockTransferDiscrepancyException>(() =>
            new StockTransferDiscrepancyValidator().Validate(ValidCommand() with
            {
                DiscrepancyType = type,
                ExpectedQuantity = expected,
                ObservedQuantity = observed
            }));

        Assert.Equal(400, exception.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validator_RejectsBlankDiscrepancyReason(string reason)
    {
        var exception = Assert.Throws<StockTransferDiscrepancyException>(() =>
            new StockTransferDiscrepancyValidator().Validate(ValidCommand() with { Reason = reason }));

        Assert.Equal("invalid_request", exception.Code);
        Assert.Equal(400, exception.StatusCode);
    }

    [Fact]
    public void Validator_RejectsEvidenceOutsideSupportedLimits()
    {
        var validator = new StockTransferDiscrepancyValidator();

        var tooManyReferences = Assert.Throws<StockTransferDiscrepancyException>(() =>
            validator.Validate(ValidCommand() with { Evidence = Enumerable.Repeat("photo", 21).ToArray() }));
        var blankReference = Assert.Throws<StockTransferDiscrepancyException>(() =>
            validator.Validate(ValidCommand() with { Evidence = ["photo", "  "] }));
        var oversizedReference = Assert.Throws<StockTransferDiscrepancyException>(() =>
            validator.Validate(ValidCommand() with { Evidence = [new string('x', 2001)] }));

        Assert.Equal("invalid_request", tooManyReferences.Code);
        Assert.Equal("invalid_request", blankReference.Code);
        Assert.Equal("invalid_request", oversizedReference.Code);
    }

    [Fact]
    public void Validator_RejectsOversizedNotesAndEmptyIdempotencyKey()
    {
        var validator = new StockTransferDiscrepancyValidator();

        var oversizedNotes = Assert.Throws<StockTransferDiscrepancyException>(() =>
            validator.Validate(ValidCommand() with { Notes = new string('n', 4001) }));
        var emptyKey = Assert.Throws<StockTransferDiscrepancyException>(() =>
            validator.Validate(ValidCommand() with { IdempotencyKey = Guid.Empty }));

        Assert.Equal("invalid_request", oversizedNotes.Code);
        Assert.Equal("invalid_request", emptyKey.Code);
    }

    [Fact]
    public void Validator_RejectsMissingEmployeeCredentials()
    {
        var exception = Assert.Throws<StockTransferDiscrepancyException>(() =>
            new StockTransferDiscrepancyValidator().Validate(
                ValidCommand() with { EmployeeCredentials = null }));

        Assert.Equal("invalid_employee_credentials", exception.Code);
        Assert.Equal(401, exception.StatusCode);
    }

    [Fact]
    public async Task Handler_UsesAuthenticatedDestinationShopAndValidatesEmployee()
    {
        var employee = new EmployeeValidator();
        var repository = new DiscrepancyRepository();
        var handler = new StockTransferDiscrepancyCommandHandler(
            new StockTransferDiscrepancyValidator(), employee, repository, new ShopSession());

        var result = await handler.HandleAsync(ValidCommand() with
        {
            DiscrepancyType = " short ",
            Reason = "  Missing units  ",
            Notes = "  Counted at receiving  ",
            Evidence = ["  photo-1  "]
        });

        Assert.Equal(71, employee.CompanyId);
        Assert.Equal(EmployeeProtectedOperation.StockTransferDiscrepancyRegister, employee.Operation);
        Assert.Equal(83, repository.DestinationShopId);
        Assert.Equal(91, repository.Actor!.EmployeeId);
        Assert.Equal("SHORT", repository.Command!.DiscrepancyType);
        Assert.Equal("Missing units", repository.Command.Reason);
        Assert.Equal("Counted at receiving", repository.Command.Notes);
        Assert.Equal("photo-1", repository.Command.Evidence![0]);
        Assert.Equal("OPEN", result.Status);
    }

    [Fact]
    public async Task Handler_RejectsInvalidRequestBeforeCredentialValidation()
    {
        var employee = new EmployeeValidator();
        var repository = new DiscrepancyRepository();
        var handler = new StockTransferDiscrepancyCommandHandler(
            new StockTransferDiscrepancyValidator(), employee, repository, new ShopSession());

        var exception = await Assert.ThrowsAsync<StockTransferDiscrepancyException>(() =>
            handler.HandleAsync(ValidCommand() with { ExpectedQuantity = 0, ObservedQuantity = 2 }));

        Assert.Equal(400, exception.StatusCode);
        Assert.False(employee.Called);
        Assert.Null(repository.Command);
    }

    [Fact]
    public async Task Handler_RejectsMissingSessionAndTranslatesCredentialFailure()
    {
        var repository = new DiscrepancyRepository();
        var missingSession = new StockTransferDiscrepancyCommandHandler(
            new StockTransferDiscrepancyValidator(), new EmployeeValidator(), repository, new ShopSession(0, 0));
        var sessionError = await Assert.ThrowsAsync<StockTransferDiscrepancyException>(
            () => missingSession.HandleAsync(ValidCommand()));
        Assert.Equal("shop_session_required", sessionError.Code);

        var employee = new EmployeeValidator
        {
            Failure = new EmployeeCredentialChallengeException("invalid_employee_credentials", "Invalid credentials.", 401)
        };
        var handler = new StockTransferDiscrepancyCommandHandler(
            new StockTransferDiscrepancyValidator(), employee, repository, new ShopSession());
        var credentialError = await Assert.ThrowsAsync<StockTransferDiscrepancyException>(
            () => handler.HandleAsync(ValidCommand()));
        Assert.Equal("invalid_employee_credentials", credentialError.Code);
        Assert.Null(repository.Command);
    }

    [Theory]
    [InlineData("EMPLOYEE", true)]
    [InlineData("MANAGER", true)]
    [InlineData("ADMIN", true)]
    [InlineData("TECHNICIAN", false)]
    [InlineData("CUSTOMER", false)]
    [InlineData(null, false)]
    public void RegisterPermission_AllowsOnlyApprovedProfiles(string? profile, bool expected)
    {
        Assert.Equal(expected, StockTransferDiscrepancyRegisterPermission.IsAllowedProfile(profile));
    }

    [Theory]
    [InlineData("MANAGER", true)]
    [InlineData("ADMIN", true)]
    [InlineData("EMPLOYEE", false)]
    [InlineData("TECHNICIAN", false)]
    [InlineData("CUSTOMER", false)]
    [InlineData(null, false)]
    public void ResolvePermission_AllowsOnlyManagerAndAdminProfiles(string? profile, bool expected)
    {
        Assert.Equal(expected, StockTransferDiscrepancyResolvePermission.IsAllowedProfile(profile));
    }

    [Fact]
    public async Task ResolutionHandler_UsesFreshCredentialsAndAllowsManager()
    {
        var employee = new EmployeeValidator { Profile = "MANAGER" };
        var repository = new ResolutionRepository();
        var handler = new StockTransferDiscrepancyResolutionCommandHandler(
            employee, repository, new ShopSession());
        var command = new ResolveStockTransferDiscrepancyCommand(
            5001, 7001, "  Verified exceptional closure  ",
            new EmployeeCredentialChallenge("manager", "secret"), Guid.NewGuid());

        var result = await handler.HandleAsync(command);

        Assert.Equal(71, employee.CompanyId);
        Assert.Equal(EmployeeProtectedOperation.StockTransferDiscrepancyResolve, employee.Operation);
        Assert.Equal(83, repository.DestinationShopId);
        Assert.Equal(91, repository.Actor!.EmployeeId);
        Assert.Equal("Verified exceptional closure", repository.Command!.Reason);
        Assert.Equal("RESOLVED_ADMINISTRATIVELY", result.Status);
        Assert.Equal("Verified exceptional closure", result.ResolutionReason);
    }

    [Fact]
    public async Task ResolutionHandler_RejectsEmployeeProfileAndInvalidRequest()
    {
        var employee = new EmployeeValidator();
        var repository = new ResolutionRepository();
        var handler = new StockTransferDiscrepancyResolutionCommandHandler(
            employee, repository, new ShopSession());
        var valid = new ResolveStockTransferDiscrepancyCommand(
            5001, 7001, "Administrative reason",
            new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid());

        var denied = await Assert.ThrowsAsync<StockTransferDiscrepancyException>(
            () => handler.HandleAsync(valid));
        var blankReason = await Assert.ThrowsAsync<StockTransferDiscrepancyException>(
            () => handler.HandleAsync(valid with { Reason = " " }));
        var emptyKey = await Assert.ThrowsAsync<StockTransferDiscrepancyException>(
            () => handler.HandleAsync(valid with { IdempotencyKey = Guid.Empty }));

        Assert.Equal("employee_permission_denied", denied.Code);
        Assert.Equal(403, denied.StatusCode);
        Assert.Equal("invalid_request", blankReason.Code);
        Assert.Equal("invalid_request", emptyKey.Code);
        Assert.Null(repository.Command);
    }

    [Fact]
    public async Task ResolutionHandler_RejectsMissingSessionAndTranslatesCredentialFailure()
    {
        var repository = new ResolutionRepository();
        var valid = new ResolveStockTransferDiscrepancyCommand(
            5001, 7001, "Administrative reason",
            new EmployeeCredentialChallenge("manager", "secret"), Guid.NewGuid());
        var missingSession = new StockTransferDiscrepancyResolutionCommandHandler(
            new EmployeeValidator { Profile = "MANAGER" }, repository, new ShopSession(0, 0));
        var sessionError = await Assert.ThrowsAsync<StockTransferDiscrepancyException>(
            () => missingSession.HandleAsync(valid));
        var failedCredentials = new StockTransferDiscrepancyResolutionCommandHandler(
            new EmployeeValidator
            {
                Profile = "MANAGER",
                Failure = new EmployeeCredentialChallengeException("invalid_employee_credentials", "Invalid credentials.", 401)
            }, repository, new ShopSession());
        var credentialError = await Assert.ThrowsAsync<StockTransferDiscrepancyException>(
            () => failedCredentials.HandleAsync(valid));

        Assert.Equal("shop_session_required", sessionError.Code);
        Assert.Equal("invalid_employee_credentials", credentialError.Code);
        Assert.Null(repository.Command);
    }

    private static RegisterStockTransferDiscrepancyCommand ValidCommand() => new(
        5001, 6001, "SHORT", 5, 3, "Missing units", null, [],
        new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid());

    private sealed class ShopSession(long companyId = 71, long shopId = 83) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }

    private sealed class EmployeeValidator : IEmployeeCredentialChallengeValidator
    {
        public bool Called { get; private set; }
        public long CompanyId { get; private set; }
        public EmployeeProtectedOperation Operation { get; private set; }
        public EmployeeCredentialChallengeException? Failure { get; init; }
        public string Profile { get; init; } = "EMPLOYEE";

        public Task<ValidatedEmployee> ValidateAsync(
            EmployeeCredentialChallenge challenge, long companyId,
            EmployeeProtectedOperation operation, CancellationToken cancellationToken = default)
        {
            Called = true;
            CompanyId = companyId;
            Operation = operation;
            if (Failure is not null)
                throw Failure;
            return Task.FromResult(new ValidatedEmployee(91, "Verified Employee", Profile));
        }
    }

    private sealed class ResolutionRepository : IStockTransferDiscrepancyResolutionRepository
    {
        public ResolveStockTransferDiscrepancyCommand? Command { get; private set; }
        public long DestinationShopId { get; private set; }
        public ValidatedEmployee? Actor { get; private set; }

        public Task<StockTransferDiscrepancyResolvedDto> ResolveAsync(
            ResolveStockTransferDiscrepancyCommand command, long companyId,
            long destinationShopId, ValidatedEmployee actor, CancellationToken cancellationToken = default)
        {
            Command = command;
            DestinationShopId = destinationShopId;
            Actor = actor;
            return Task.FromResult(new StockTransferDiscrepancyResolvedDto(
                command.DiscrepancyId, command.StockTransferId, "RESOLVED_ADMINISTRATIVELY",
                command.Reason!, DateTime.UtcNow, actor.EmployeeId, actor.EmployeeNameSnapshot));
        }
    }

    private sealed class DiscrepancyRepository : IStockTransferDiscrepancyRepository
    {
        public RegisterStockTransferDiscrepancyCommand? Command { get; private set; }
        public long DestinationShopId { get; private set; }
        public ValidatedEmployee? Actor { get; private set; }

        public Task<StockTransferDiscrepancyRegisteredDto> RegisterAsync(
            RegisterStockTransferDiscrepancyCommand command, long companyId,
            long destinationShopId, ValidatedEmployee actor, CancellationToken cancellationToken = default)
        {
            Command = command;
            DestinationShopId = destinationShopId;
            Actor = actor;
            return Task.FromResult(new StockTransferDiscrepancyRegisteredDto(
                101, command.StockTransferId, command.StockTransferLineId,
                command.DiscrepancyType!, command.ExpectedQuantity, command.ObservedQuantity,
                command.Reason!, command.Notes, command.Evidence ?? [], actor.EmployeeId,
                actor.EmployeeNameSnapshot, DateTime.UtcNow, "OPEN"));
        }
    }
}
