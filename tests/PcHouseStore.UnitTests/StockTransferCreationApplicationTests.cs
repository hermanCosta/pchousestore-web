using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;
using PcHouseStore.Application.Stock.Transfers;

namespace PcHouseStore.UnitTests;

public sealed class StockTransferCreationApplicationTests
{
    [Fact]
    public async Task Handler_ValidatesFreshCredentialsAndPassesAuthenticatedShopScope()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new StockTransferCreationCommandHandler(
            new StockTransferCreationValidator(), employeeValidator, repository, new TestShopSession(71, 82));
        var command = ValidCommand();

        var result = await handler.HandleAsync(command);

        Assert.Equal(71, employeeValidator.CompanyId);
        Assert.Equal(EmployeeProtectedOperation.StockTransferCreate, employeeValidator.Operation);
        Assert.Equal(command, repository.Command);
        Assert.Equal(71, repository.CompanyId);
        Assert.Equal(82, repository.SourceShopId);
        Assert.Equal(91, repository.Actor!.EmployeeId);
        Assert.Equal(5001, result.Id);
    }

    [Fact]
    public async Task Handler_RejectsDuplicateProductsBeforeCredentialValidation()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new StockTransferCreationCommandHandler(
            new StockTransferCreationValidator(), employeeValidator, repository, new TestShopSession(71, 82));
        var command = ValidCommand() with
        {
            Lines = [new StockTransferLineSelection(2001, 1), new StockTransferLineSelection(2001, 2)]
        };

        var exception = await Assert.ThrowsAsync<StockTransferCreationException>(() =>
            handler.HandleAsync(command));

        Assert.Equal(400, exception.StatusCode);
        Assert.False(employeeValidator.Called);
        Assert.Null(repository.Command);
    }

    [Fact]
    public async Task Handler_AcceptsSerializedOnlyTransferAndPassesUnitSelection()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new StockTransferCreationCommandHandler(
            new StockTransferCreationValidator(), employeeValidator, repository, new TestShopSession(71, 82));
        var command = ValidCommand() with
        {
            Lines = null,
            SerializedUnits = [new StockTransferSerializedUnitSelection(3001)]
        };

        await handler.HandleAsync(command);

        Assert.True(employeeValidator.Called);
        Assert.Equal(command, repository.Command);
        Assert.Equal(3001, Assert.Single(repository.Command!.SerializedUnits!).RefurbishedUnitId);
    }

    [Fact]
    public async Task Handler_RejectsDuplicateSerializedUnitsBeforeCredentialValidation()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new StockTransferCreationCommandHandler(
            new StockTransferCreationValidator(), employeeValidator, repository, new TestShopSession(71, 82));
        var command = ValidCommand() with
        {
            Lines = null,
            SerializedUnits =
            [
                new StockTransferSerializedUnitSelection(3001),
                new StockTransferSerializedUnitSelection(3001)
            ]
        };

        var exception = await Assert.ThrowsAsync<StockTransferCreationException>(() =>
            handler.HandleAsync(command));

        Assert.Equal(400, exception.StatusCode);
        Assert.False(employeeValidator.Called);
        Assert.Null(repository.Command);
    }

    [Fact]
    public async Task Handler_RejectsSameSourceAndDestinationShop()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new StockTransferCreationCommandHandler(
            new StockTransferCreationValidator(), employeeValidator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<StockTransferCreationException>(() =>
            handler.HandleAsync(ValidCommand() with { DestinationShopId = 82 }));

        Assert.Equal(401, exception.StatusCode);
        Assert.False(employeeValidator.Called);
        Assert.Null(repository.Command);
    }

    [Fact]
    public async Task Handler_RejectsMissingCredentialsAndEmptyIdempotencyKey()
    {
        var handler = new StockTransferCreationCommandHandler(
            new StockTransferCreationValidator(), new CapturingEmployeeValidator(),
            new CapturingRepository(), new TestShopSession(71, 82));

        var missingCredentials = await Assert.ThrowsAsync<StockTransferCreationException>(() =>
            handler.HandleAsync(ValidCommand() with { EmployeeCredentials = null }));
        var missingKey = await Assert.ThrowsAsync<StockTransferCreationException>(() =>
            handler.HandleAsync(ValidCommand() with { IdempotencyKey = Guid.Empty }));

        Assert.Equal(401, missingCredentials.StatusCode);
        Assert.Equal(400, missingKey.StatusCode);
    }

    [Fact]
    public async Task Handler_TranslatesEmployeeCredentialFailureWithoutCreatingTransfer()
    {
        var employeeValidator = new CapturingEmployeeValidator
        {
            Failure = new EmployeeCredentialChallengeException(
                "invalid_employee_credentials", "Invalid employee credentials.", 401)
        };
        var repository = new CapturingRepository();
        var handler = new StockTransferCreationCommandHandler(
            new StockTransferCreationValidator(), employeeValidator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<StockTransferCreationException>(() =>
            handler.HandleAsync(ValidCommand()));

        Assert.Equal("invalid_employee_credentials", exception.Code);
        Assert.Equal(401, exception.StatusCode);
        Assert.Null(repository.Command);
    }

    private static CreateStockTransferCommand ValidCommand() => new(
        93, [new StockTransferLineSelection(2001, 2)],
        new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid());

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

    private sealed class CapturingRepository : IStockTransferCreationRepository
    {
        public CreateStockTransferCommand? Command { get; private set; }
        public long CompanyId { get; private set; }
        public long SourceShopId { get; private set; }
        public ValidatedEmployee? Actor { get; private set; }

        public Task<StockTransferCreatedDto> CreateAsync(
            CreateStockTransferCommand command,
            long companyId,
            long sourceShopId,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            Command = command;
            CompanyId = companyId;
            SourceShopId = sourceShopId;
            Actor = actor;
            return Task.FromResult(new StockTransferCreatedDto(
                5001, sourceShopId, command.DestinationShopId, "DRAFT", DateTime.UtcNow,
                actor.EmployeeId, actor.EmployeeNameSnapshot,
                [new StockTransferCreatedLineDto(6001, 2001, 2)]));
        }
    }
}
