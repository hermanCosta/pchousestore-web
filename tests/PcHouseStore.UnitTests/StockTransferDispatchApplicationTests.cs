using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;
using PcHouseStore.Application.Stock.Transfers;

namespace PcHouseStore.UnitTests;

public sealed class StockTransferDispatchApplicationTests
{
    [Fact]
    public async Task Handler_ValidatesFreshCredentialsAndPassesAuthenticatedSourceShopScope()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new StockTransferDispatchCommandHandler(
            new StockTransferDispatchValidator(),
            employeeValidator,
            repository,
            new TestShopSession(71, 82));
        var command = ValidCommand();

        var result = await handler.HandleAsync(command);

        Assert.Equal(71, employeeValidator.CompanyId);
        Assert.Equal(EmployeeProtectedOperation.StockTransferDispatch, employeeValidator.Operation);
        Assert.Equal(command, repository.Command);
        Assert.Equal(71, repository.CompanyId);
        Assert.Equal(82, repository.SourceShopId);
        Assert.Equal(91, repository.Actor!.EmployeeId);
        Assert.Equal(5001, result.Id);
        Assert.Equal("IN_TRANSIT", result.Status);
    }

    [Fact]
    public async Task Handler_RejectsInvalidTransferIdBeforeCredentialValidation()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new StockTransferDispatchCommandHandler(
            new StockTransferDispatchValidator(),
            employeeValidator,
            repository,
            new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<StockTransferDispatchException>(() =>
            handler.HandleAsync(ValidCommand() with { StockTransferId = 0 }));

        Assert.Equal(400, exception.StatusCode);
        Assert.False(employeeValidator.Called);
        Assert.Null(repository.Command);
    }

    [Fact]
    public async Task Handler_RejectsMissingCredentialsAndEmptyIdempotencyKey()
    {
        var handler = new StockTransferDispatchCommandHandler(
            new StockTransferDispatchValidator(),
            new CapturingEmployeeValidator(),
            new CapturingRepository(),
            new TestShopSession(71, 82));

        var missingCredentials = await Assert.ThrowsAsync<StockTransferDispatchException>(() =>
            handler.HandleAsync(ValidCommand() with { EmployeeCredentials = null }));
        var missingKey = await Assert.ThrowsAsync<StockTransferDispatchException>(() =>
            handler.HandleAsync(ValidCommand() with { IdempotencyKey = Guid.Empty }));

        Assert.Equal(401, missingCredentials.StatusCode);
        Assert.Equal(400, missingKey.StatusCode);
    }

    [Fact]
    public async Task Handler_TranslatesEmployeeCredentialFailureWithoutDispatching()
    {
        var employeeValidator = new CapturingEmployeeValidator
        {
            Failure = new EmployeeCredentialChallengeException(
                "invalid_employee_credentials", "Invalid employee credentials.", 401)
        };
        var repository = new CapturingRepository();
        var handler = new StockTransferDispatchCommandHandler(
            new StockTransferDispatchValidator(),
            employeeValidator,
            repository,
            new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<StockTransferDispatchException>(() =>
            handler.HandleAsync(ValidCommand()));

        Assert.Equal("invalid_employee_credentials", exception.Code);
        Assert.Equal(401, exception.StatusCode);
        Assert.Null(repository.Command);
    }

    [Fact]
    public async Task Handler_RejectsMissingShopSession()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new StockTransferDispatchCommandHandler(
            new StockTransferDispatchValidator(),
            employeeValidator,
            repository,
            new TestShopSession(0, 0));

        var exception = await Assert.ThrowsAsync<StockTransferDispatchException>(() =>
            handler.HandleAsync(ValidCommand()));

        Assert.Equal("shop_session_required", exception.Code);
        Assert.Equal(401, exception.StatusCode);
        Assert.False(employeeValidator.Called);
        Assert.Null(repository.Command);
    }

    private static DispatchStockTransferCommand ValidCommand() => new(
        5001,
        new EmployeeCredentialChallenge("employee", "secret"),
        Guid.NewGuid());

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
            if (Failure is not null)
                throw Failure;
            return Task.FromResult(new ValidatedEmployee(91, "Verified Employee", "EMPLOYEE"));
        }
    }

    private sealed class CapturingRepository : IStockTransferDispatchRepository
    {
        public DispatchStockTransferCommand? Command { get; private set; }
        public long CompanyId { get; private set; }
        public long SourceShopId { get; private set; }
        public ValidatedEmployee? Actor { get; private set; }

        public Task<StockTransferDispatchedDto> DispatchAsync(
            DispatchStockTransferCommand command,
            long companyId,
            long sourceShopId,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            Command = command;
            CompanyId = companyId;
            SourceShopId = sourceShopId;
            Actor = actor;
            return Task.FromResult(new StockTransferDispatchedDto(
                command.StockTransferId,
                "IN_TRANSIT",
                DateTime.UtcNow,
                actor.EmployeeId,
                actor.EmployeeNameSnapshot,
                [new StockTransferDispatchedLineDto(6001, 2001, 2)]));
        }
    }
}
