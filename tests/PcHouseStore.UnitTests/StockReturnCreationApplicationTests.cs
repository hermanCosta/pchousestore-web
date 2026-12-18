using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;
using PcHouseStore.Application.Stock.Returns;

namespace PcHouseStore.UnitTests;

public sealed class StockReturnCreationApplicationTests
{
    [Fact]
    public async Task Handler_ValidatesFreshCredentialsAndPassesShopScopedCommandAndActor()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new StockReturnCreationCommandHandler(
            new StockReturnCreationValidator(), employeeValidator, repository, new TestShopSession(71, 82));
        var command = ValidCommand();

        var result = await handler.HandleAsync(command);

        Assert.Equal(71, employeeValidator.CompanyId);
        Assert.Equal(EmployeeProtectedOperation.SaleStock, employeeValidator.Operation);
        Assert.Equal(command, repository.Command);
        Assert.Equal(91, repository.Actor!.EmployeeId);
        Assert.Equal("5001", result.Id);
    }

    [Fact]
    public async Task Handler_RejectsDuplicateSourceItemsBeforeCredentialValidation()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new StockReturnCreationCommandHandler(
            new StockReturnCreationValidator(), employeeValidator, repository, new TestShopSession(71, 82));
        var command = ValidCommand() with
        {
            Lines = [new StockReturnLineSelection(2001, 1), new StockReturnLineSelection(2001, 2)]
        };

        var exception = await Assert.ThrowsAsync<StockReturnCreationException>(() =>
            handler.HandleAsync(command));

        Assert.Equal(400, exception.StatusCode);
        Assert.False(employeeValidator.Called);
        Assert.Null(repository.Command);
    }

    [Fact]
    public async Task Handler_RejectsInvalidAggregateTargetBeforeCredentialValidation()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new StockReturnCreationCommandHandler(
            new StockReturnCreationValidator(), employeeValidator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<StockReturnCreationException>(() =>
            handler.HandleAsync(ValidCommand() with { SaleId = null, ServiceOrderId = null }));

        Assert.Equal(400, exception.StatusCode);
        Assert.False(employeeValidator.Called);
        Assert.Null(repository.Command);
    }

    [Fact]
    public async Task Handler_RejectsMissingCredentialsAndEmptyIdempotencyKey()
    {
        var handler = new StockReturnCreationCommandHandler(
            new StockReturnCreationValidator(), new CapturingEmployeeValidator(),
            new CapturingRepository(), new TestShopSession(71, 82));

        var missingCredentials = await Assert.ThrowsAsync<StockReturnCreationException>(() =>
            handler.HandleAsync(ValidCommand() with { EmployeeCredentials = null }));
        var missingKey = await Assert.ThrowsAsync<StockReturnCreationException>(() =>
            handler.HandleAsync(ValidCommand() with { IdempotencyKey = Guid.Empty }));

        Assert.Equal(401, missingCredentials.StatusCode);
        Assert.Equal(400, missingKey.StatusCode);
    }

    [Fact]
    public async Task Handler_TranslatesEmployeeCredentialFailureWithoutCreatingReturn()
    {
        var employeeValidator = new CapturingEmployeeValidator
        {
            Failure = new EmployeeCredentialChallengeException(
                "invalid_employee_credentials", "Invalid employee credentials.", 401)
        };
        var repository = new CapturingRepository();
        var handler = new StockReturnCreationCommandHandler(
            new StockReturnCreationValidator(), employeeValidator, repository, new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<StockReturnCreationException>(() =>
            handler.HandleAsync(ValidCommand()));

        Assert.Equal("invalid_employee_credentials", exception.Code);
        Assert.Equal(401, exception.StatusCode);
        Assert.Null(repository.Command);
    }

    private static CreateStockReturnCommand ValidCommand() => new(
        1001, null, 3001, [new StockReturnLineSelection(2001, 2)], "Physical return",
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

    private sealed class CapturingRepository : IStockReturnCreationRepository
    {
        public CreateStockReturnCommand? Command { get; private set; }
        public ValidatedEmployee? Actor { get; private set; }

        public Task<StockReturnCreatedDto> CreateAsync(
            CreateStockReturnCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            Command = command;
            Actor = actor;
            return Task.FromResult(new StockReturnCreatedDto(
                "5001", command.SaleId?.ToString(), command.ServiceOrderId?.ToString(),
                command.RefundPaymentTransactionId?.ToString(), "RECEIVED", DateTime.UtcNow,
                actor.EmployeeId, actor.EmployeeNameSnapshot,
                [new StockReturnCreatedLineDto("6001", "2001", "4001", 2, "PENDING_INSPECTION")]));
        }
    }
}
