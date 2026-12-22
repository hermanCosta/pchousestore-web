using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;
using PcHouseStore.Application.Stock.Transfers;

namespace PcHouseStore.UnitTests;

public sealed class StockTransferReceiptApplicationTests
{
    [Fact]
    public async Task Handler_UsesAuthenticatedDestinationShopAndValidatesEmployee()
    {
        var employee = new EmployeeValidator();
        var repository = new ReceiptRepository();
        var handler = new StockTransferReceiptCommandHandler(new StockTransferReceiptValidator(), employee, repository, new ShopSession());
        var command = new ReceiveStockTransferCommand(5001, [new StockTransferReceiptLineSelection(6001, 2)], new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid());

        var result = await handler.HandleAsync(command);

        Assert.Equal(71, employee.CompanyId);
        Assert.Equal(EmployeeProtectedOperation.StockTransferReceive, employee.Operation);
        Assert.Equal(83, repository.DestinationShopId);
        Assert.Equal(91, repository.Actor!.EmployeeId);
        Assert.Equal(command, repository.Command);
        Assert.Equal("PARTIALLY_RECEIVED", result.Status);
    }

    [Fact]
    public async Task Handler_RejectsInvalidLinesBeforeCredentialValidation()
    {
        var employee = new EmployeeValidator();
        var repository = new ReceiptRepository();
        var handler = new StockTransferReceiptCommandHandler(new StockTransferReceiptValidator(), employee, repository, new ShopSession());
        var command = new ReceiveStockTransferCommand(5001, [new StockTransferReceiptLineSelection(6001, 0)], new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid());

        var exception = await Assert.ThrowsAsync<StockTransferReceiptException>(() => handler.HandleAsync(command));

        Assert.Equal(400, exception.StatusCode);
        Assert.False(employee.Called);
        Assert.Null(repository.Command);
    }

    [Fact]
    public async Task Handler_RejectsMissingLinesAndNonPositiveTransferIdBeforeCredentialValidation()
    {
        var employee = new EmployeeValidator();
        var repository = new ReceiptRepository();
        var handler = new StockTransferReceiptCommandHandler(
            new StockTransferReceiptValidator(), employee, repository, new ShopSession());

        var missingLines = await Assert.ThrowsAsync<StockTransferReceiptException>(() =>
            handler.HandleAsync(ValidCommand() with { Lines = [] }));
        var invalidTransfer = await Assert.ThrowsAsync<StockTransferReceiptException>(() =>
            handler.HandleAsync(ValidCommand() with { StockTransferId = 0 }));

        Assert.Equal("invalid_request", missingLines.Code);
        Assert.Equal(400, missingLines.StatusCode);
        Assert.Equal("invalid_request", invalidTransfer.Code);
        Assert.Equal(400, invalidTransfer.StatusCode);
        Assert.False(employee.Called);
        Assert.Null(repository.Command);
    }

    [Fact]
    public async Task Handler_RejectsDuplicateLinesMissingCredentialsAndEmptyKey()
    {
        var handler = new StockTransferReceiptCommandHandler(new StockTransferReceiptValidator(), new EmployeeValidator(), new ReceiptRepository(), new ShopSession());
        var valid = new ReceiveStockTransferCommand(5001, [new StockTransferReceiptLineSelection(6001, 1)], new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid());

        var duplicate = await Assert.ThrowsAsync<StockTransferReceiptException>(() => handler.HandleAsync(valid with { Lines = [new(6001, 1), new(6001, 2)] }));
        var credentials = await Assert.ThrowsAsync<StockTransferReceiptException>(() => handler.HandleAsync(valid with { EmployeeCredentials = null }));
        var key = await Assert.ThrowsAsync<StockTransferReceiptException>(() => handler.HandleAsync(valid with { IdempotencyKey = Guid.Empty }));

        Assert.Equal(400, duplicate.StatusCode);
        Assert.Equal(401, credentials.StatusCode);
        Assert.Equal(400, key.StatusCode);
    }

    [Fact]
    public async Task Handler_RejectsInvalidDiscrepancyResolutionIdsBeforeCredentialValidation()
    {
        var employee = new EmployeeValidator();
        var repository = new ReceiptRepository();
        var handler = new StockTransferReceiptCommandHandler(
            new StockTransferReceiptValidator(), employee, repository, new ShopSession());

        var nonPositive = await Assert.ThrowsAsync<StockTransferReceiptException>(() =>
            handler.HandleAsync(ValidCommand() with { DiscrepancyIdsToResolve = [0] }));
        var duplicate = await Assert.ThrowsAsync<StockTransferReceiptException>(() =>
            handler.HandleAsync(ValidCommand() with { DiscrepancyIdsToResolve = [701, 701] }));

        Assert.Equal("invalid_request", nonPositive.Code);
        Assert.Equal("invalid_request", duplicate.Code);
        Assert.False(employee.Called);
        Assert.Null(repository.Command);
    }

    [Fact]
    public async Task Handler_TranslatesCredentialFailureAndRejectsMissingSession()
    {
        var employee = new EmployeeValidator { Failure = new EmployeeCredentialChallengeException("invalid_employee_credentials", "Invalid credentials.", 401) };
        var repository = new ReceiptRepository();
        var handler = new StockTransferReceiptCommandHandler(new StockTransferReceiptValidator(), employee, repository, new ShopSession());

        var credentialError = await Assert.ThrowsAsync<StockTransferReceiptException>(() => handler.HandleAsync(ValidCommand()));
        Assert.Equal("invalid_employee_credentials", credentialError.Code);
        Assert.Null(repository.Command);

        var missingSession = new StockTransferReceiptCommandHandler(new StockTransferReceiptValidator(), new EmployeeValidator(), repository, new ShopSession(0, 0));
        var sessionError = await Assert.ThrowsAsync<StockTransferReceiptException>(() => missingSession.HandleAsync(ValidCommand()));
        Assert.Equal("shop_session_required", sessionError.Code);
    }

    private static ReceiveStockTransferCommand ValidCommand() => new(5001, [new(6001, 1)], new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid());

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
        public Task<ValidatedEmployee> ValidateAsync(EmployeeCredentialChallenge challenge, long companyId, EmployeeProtectedOperation operation, CancellationToken cancellationToken = default)
        {
            Called = true;
            CompanyId = companyId;
            Operation = operation;
            if (Failure is not null) throw Failure;
            return Task.FromResult(new ValidatedEmployee(91, "Verified Employee", "EMPLOYEE"));
        }
    }

    private sealed class ReceiptRepository : IStockTransferReceiptRepository
    {
        public ReceiveStockTransferCommand? Command { get; private set; }
        public long DestinationShopId { get; private set; }
        public ValidatedEmployee? Actor { get; private set; }
        public Task<StockTransferReceivedDto> ReceiveAsync(ReceiveStockTransferCommand command, long companyId, long destinationShopId, ValidatedEmployee actor, CancellationToken cancellationToken = default)
        {
            Command = command;
            DestinationShopId = destinationShopId;
            Actor = actor;
            return Task.FromResult(new StockTransferReceivedDto(command.StockTransferId, "PARTIALLY_RECEIVED", DateTime.UtcNow, actor.EmployeeId, actor.EmployeeNameSnapshot, [new(6001, 2001, 2, 2, 1)]));
        }
    }
}
