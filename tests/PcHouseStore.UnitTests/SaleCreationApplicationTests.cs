using PcHouseStore.Application.Sales.Creation;
using PcHouseStore.Application.Security;

namespace PcHouseStore.UnitTests;

public sealed class SaleCreationApplicationTests
{
    [Fact]
    public void Validator_RejectsInvalidCustomerLinesCredentialsAndIdempotencyKey()
    {
        var command = ValidCommand() with
        {
            CustomerId = 0,
            Lines = [new SaleCreationLine(0, 0)],
            EmployeeCredentials = null,
            IdempotencyKey = Guid.Empty
        };

        var errors = new SaleCreationValidator().Validate(command);

        Assert.Contains(errors, error => error.Field == nameof(command.CustomerId));
        Assert.Contains(errors, error => error.Field == "lines[0].catalogueItemId");
        Assert.Contains(errors, error => error.Field == "lines[0].quantity");
        Assert.Contains(errors, error => error.Field == nameof(command.EmployeeCredentials));
        Assert.Contains(errors, error => error.Field == "Idempotency-Key");
    }

    [Fact]
    public void Validator_RejectsNonPositiveRefurbishedUnitIdentifier()
    {
        var command = ValidCommand() with
        {
            Lines = [new SaleCreationLine(40, 1, 0)]
        };

        var errors = new SaleCreationValidator().Validate(command);

        var error = Assert.Single(errors);
        Assert.Equal("lines[0].refurbishedUnitId", error.Field);
        Assert.Equal("must_be_positive", error.Code);
    }

    [Fact]
    public async Task Handler_PreservesExactRefurbishedUnitIdentifierForRepository()
    {
        const long refurbishedUnitId = 987;
        var repository = new CapturingRepository();
        var handler = new SaleCreationCommandHandler(
            new SaleCreationValidator(),
            new CapturingEmployeeValidator(),
            repository,
            new TestShopSession(71, 82));

        await handler.HandleAsync(ValidCommand() with
        {
            Lines = [new SaleCreationLine(40, 1, refurbishedUnitId)]
        });

        Assert.Equal(refurbishedUnitId, Assert.Single(repository.Command!.Lines!).RefurbishedUnitId);
    }

    [Fact]
    public async Task Handler_ValidatesFreshEmployeeCredentialsForSaleCreateBeforeRepository()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new SaleCreationCommandHandler(
            new SaleCreationValidator(),
            employeeValidator,
            repository,
            new TestShopSession(71, 82));

        var result = await handler.HandleAsync(ValidCommand());

        Assert.Equal(EmployeeProtectedOperation.SaleCreate, employeeValidator.Operation);
        Assert.Equal(71, employeeValidator.CompanyId);
        Assert.Equal(91, repository.Actor!.EmployeeId);
        Assert.Null(Assert.Single(repository.Command!.Lines!).RefurbishedUnitId);
        Assert.NotNull(repository.Command);
        Assert.Equal(201, result.StatusCode);
        Assert.Equal("1001", result.Resource.Id);
    }

    [Fact]
    public async Task Handler_RejectsInvalidRequestBeforeCredentialValidationOrPersistence()
    {
        var employeeValidator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new SaleCreationCommandHandler(
            new SaleCreationValidator(),
            employeeValidator,
            repository,
            new TestShopSession(71, 82));

        var exception = await Assert.ThrowsAsync<SaleCreationException>(() =>
            handler.HandleAsync(ValidCommand() with { Lines = [] }));

        Assert.Equal(400, exception.StatusCode);
        Assert.False(employeeValidator.Called);
        Assert.Null(repository.Command);
    }

    private static CreateSaleCommand ValidCommand() => new(
        10,
        [new SaleCreationLine(40, 2)],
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

        public Task<ValidatedEmployee> ValidateAsync(
            EmployeeCredentialChallenge challenge,
            long companyId,
            EmployeeProtectedOperation operation,
            CancellationToken cancellationToken = default)
        {
            Called = true;
            CompanyId = companyId;
            Operation = operation;
            return Task.FromResult(new ValidatedEmployee(91, "Snapshot Employee", "EMPLOYEE"));
        }
    }

    private sealed class CapturingRepository : ISaleCreationRepository
    {
        public CreateSaleCommand? Command { get; private set; }
        public ValidatedEmployee? Actor { get; private set; }

        public Task<SaleCreationResult> CreateAsync(
            CreateSaleCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            Command = command;
            Actor = actor;
            var dto = new SaleCreatedDto("1001", "OPEN", "EUR", DateTime.UtcNow, "10", "Customer", 20m, []);
            return Task.FromResult(new SaleCreationResult(201, dto));
        }
    }
}
