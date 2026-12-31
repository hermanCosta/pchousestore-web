using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;
using PcHouseStore.Application.Stock.Transfers;

namespace PcHouseStore.UnitTests;

public sealed class StockTransferUnitDiscrepancyApplicationTests
{
    [Theory]
    [InlineData("IDENTITY_MISMATCH", "asset-2", null, null, null, null)]
    [InlineData("CONDITION", null, null, null, null, "C")]
    [InlineData("DAMAGED", null, null, null, null, "C")]
    [InlineData("OTHER", null, null, null, null, null)]
    public void Validator_AcceptsSupportedSerializedDiscrepancies(
        string type, string? asset, string? manufacturer, string? serial, string? brand, string? grade)
    {
        new StockTransferUnitDiscrepancyValidator().Validate(Valid() with
        {
            DiscrepancyType = type,
            ObservedAssetCode = asset,
            ObservedManufacturer = manufacturer,
            ObservedSerialNumber = serial,
            ObservedBrand = brand,
            ObservedConditionGradeCode = grade
        });
    }

    [Theory]
    [InlineData("UNKNOWN")]
    [InlineData("")]
    [InlineData(" ")]
    public void Validator_RejectsUnsupportedType(string type)
    {
        var error = Assert.Throws<StockTransferDiscrepancyException>(() =>
            new StockTransferUnitDiscrepancyValidator().Validate(Valid() with { DiscrepancyType = type }));
        Assert.Equal(400, error.StatusCode);
    }

    [Fact]
    public void Validator_RequiresObservedIdentityOrConditionForRelevantTypes()
    {
        var validator = new StockTransferUnitDiscrepancyValidator();
        Assert.Throws<StockTransferDiscrepancyException>(() =>
            validator.Validate(Valid() with { DiscrepancyType = "IDENTITY_MISMATCH", ObservedAssetCode = null }));
        Assert.Throws<StockTransferDiscrepancyException>(() =>
            validator.Validate(Valid() with { DiscrepancyType = "CONDITION" }));
    }

    [Fact]
    public void Validator_RejectsInvalidEvidenceReasonAndIdempotency()
    {
        var validator = new StockTransferUnitDiscrepancyValidator();
        Assert.Throws<StockTransferDiscrepancyException>(() => validator.Validate(Valid() with { Reason = " " }));
        Assert.Throws<StockTransferDiscrepancyException>(() => validator.Validate(Valid() with { Evidence = [" "] }));
        Assert.Throws<StockTransferDiscrepancyException>(() => validator.Validate(Valid() with { IdempotencyKey = Guid.Empty }));
        Assert.Throws<StockTransferDiscrepancyException>(() => validator.Validate(Valid() with { Evidence = Enumerable.Repeat("e", 21).ToArray() }));
    }

    [Fact]
    public async Task Handler_UsesSessionAndFreshEmployeeCredentialsAndNormalizesRequest()
    {
        var employee = new EmployeeValidator();
        var repository = new Repository();
        var handler = new StockTransferUnitDiscrepancyCommandHandler(
            new StockTransferUnitDiscrepancyValidator(), employee, repository, new ShopSession());
        await handler.HandleAsync(Valid() with
        {
            DiscrepancyType = " identity_mismatch ",
            ObservedAssetCode = " asset-2 ",
            Reason = " mismatch ",
            Evidence = [" photo-1 "]
        });
        Assert.Equal(71, employee.CompanyId);
        Assert.Equal(EmployeeProtectedOperation.StockTransferDiscrepancyRegister, employee.Operation);
        Assert.Equal(83, repository.ShopId);
        Assert.Equal(91, repository.Actor!.EmployeeId);
        Assert.Equal("IDENTITY_MISMATCH", repository.Command!.DiscrepancyType);
        Assert.Equal("asset-2", repository.Command.ObservedAssetCode);
        Assert.Equal("mismatch", repository.Command.Reason);
        Assert.Equal("photo-1", repository.Command.Evidence![0]);
    }

    [Fact]
    public async Task Handler_RejectsUnauthorizedProfileAndMissingSession()
    {
        var repository = new Repository();
        var unauthorized = new StockTransferUnitDiscrepancyCommandHandler(
            new StockTransferUnitDiscrepancyValidator(), new EmployeeValidator("CUSTOMER"),
            repository, new ShopSession());
        var denied = await Assert.ThrowsAsync<StockTransferDiscrepancyException>(() => unauthorized.HandleAsync(Valid()));
        Assert.Equal(403, denied.StatusCode);
        var noSession = new StockTransferUnitDiscrepancyCommandHandler(
            new StockTransferUnitDiscrepancyValidator(), new EmployeeValidator(),
            repository, new ShopSession(0, 0));
        var missing = await Assert.ThrowsAsync<StockTransferDiscrepancyException>(() => noSession.HandleAsync(Valid()));
        Assert.Equal("shop_session_required", missing.Code);
    }

    private static RegisterStockTransferUnitDiscrepancyCommand Valid() => new(
        5001, 6001, "IDENTITY_MISMATCH", "asset-2", null, null, null, null,
        null, null, null, "Identity mismatch", null, ["photo-1"],
        new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid());

    private sealed class ShopSession(long companyId = 71, long shopId = 83) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }

    private sealed class EmployeeValidator(string profile = "EMPLOYEE") : IEmployeeCredentialChallengeValidator
    {
        public long CompanyId { get; private set; }
        public EmployeeProtectedOperation Operation { get; private set; }
        public Task<ValidatedEmployee> ValidateAsync(EmployeeCredentialChallenge challenge, long companyId,
            EmployeeProtectedOperation operation, CancellationToken cancellationToken = default)
        {
            CompanyId = companyId;
            Operation = operation;
            return Task.FromResult(new ValidatedEmployee(91, "Verified Employee", profile));
        }
    }

    private sealed class Repository : IStockTransferUnitDiscrepancyRepository
    {
        public RegisterStockTransferUnitDiscrepancyCommand? Command { get; private set; }
        public long ShopId { get; private set; }
        public ValidatedEmployee? Actor { get; private set; }
        public Task<StockTransferUnitDiscrepancyRegisteredDto> RegisterAsync(
            RegisterStockTransferUnitDiscrepancyCommand command, long companyId, long destinationShopId,
            ValidatedEmployee actor, CancellationToken cancellationToken = default)
        {
            Command = command;
            ShopId = destinationShopId;
            Actor = actor;
            return Task.FromResult(new StockTransferUnitDiscrepancyRegisteredDto(
                101, command.StockTransferId, command.StockTransferUnitLineId, command.DiscrepancyType!,
                "{}", "{}", "{}", "{}", command.Reason!, command.Notes, command.Evidence ?? [],
                actor.EmployeeId, actor.EmployeeNameSnapshot, DateTime.UtcNow, "OPEN"));
        }
    }
}
