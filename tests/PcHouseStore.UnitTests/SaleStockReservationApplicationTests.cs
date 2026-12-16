using PcHouseStore.Application.Sales.Stock;
using PcHouseStore.Application.Security;

namespace PcHouseStore.UnitTests;

public sealed class SaleStockReservationApplicationTests
{
    [Fact]
    public async Task Reserve_ValidatesFreshEmployeeCredentialsAndPassesServerResolvedActor()
    {
        var validator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new SaleStockReservationCommandHandler(
            validator, repository, new TestShopSession(71, 82));

        var result = await handler.ReserveAsync(ValidReserveCommand());

        Assert.Equal(EmployeeProtectedOperation.SaleStock, validator.Operation);
        Assert.Equal(71L, validator.CompanyId);
        Assert.Equal(91, repository.Actor!.EmployeeId);
        Assert.Equal(1001L, repository.ReserveCommand!.SaleId);
        Assert.Equal(2001L, repository.ReserveCommand.SaleItemId);
        Assert.Equal(2, result.ReservedQuantity);
    }

    [Fact]
    public async Task Release_ValidatesFreshEmployeeCredentialsAndPassesCommand()
    {
        var validator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new SaleStockReservationCommandHandler(
            validator, repository, new TestShopSession(71, 82));
        var command = new ReleaseSaleStockCommand(
            1001, 2001, 1, new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid());

        await handler.ReleaseAsync(command);

        Assert.Equal(EmployeeProtectedOperation.SaleStock, validator.Operation);
        Assert.Equal(command, repository.ReleaseCommand);
        Assert.Equal(91, repository.Actor!.EmployeeId);
    }

    [Theory]
    [InlineData(0, 2001, 1)]
    [InlineData(1001, 0, 1)]
    [InlineData(1001, 2001, 0)]
    public async Task Reserve_RejectsInvalidIdentifiersOrQuantityBeforeValidation(
        long saleId, long saleItemId, int quantity)
    {
        var validator = new CapturingEmployeeValidator();
        var repository = new CapturingRepository();
        var handler = new SaleStockReservationCommandHandler(
            validator, repository, new TestShopSession(71, 82));

        await Assert.ThrowsAsync<SaleStockReservationException>(() => handler.ReserveAsync(
            new ReserveSaleStockCommand(saleId, saleItemId, quantity,
                new EmployeeCredentialChallenge("employee", "secret"), Guid.NewGuid())));

        Assert.False(validator.Called);
        Assert.Null(repository.ReserveCommand);
    }

    [Fact]
    public async Task Reserve_RejectsMissingCredentialsAndEmptyIdempotencyKey()
    {
        var handler = new SaleStockReservationCommandHandler(
            new CapturingEmployeeValidator(), new CapturingRepository(), new TestShopSession(71, 82));

        var missingCredentials = await Assert.ThrowsAsync<SaleStockReservationException>(() =>
            handler.ReserveAsync(new ReserveSaleStockCommand(1001, 2001, 1, null, Guid.NewGuid())));
        var missingKey = await Assert.ThrowsAsync<SaleStockReservationException>(() =>
            handler.ReserveAsync(new ReserveSaleStockCommand(1001, 2001, 1,
                new EmployeeCredentialChallenge("employee", "secret"), Guid.Empty)));

        Assert.Equal(401, missingCredentials.StatusCode);
        Assert.Equal(400, missingKey.StatusCode);
    }

    [Theory]
    [InlineData("EMPLOYEE")]
    [InlineData("MANAGER")]
    [InlineData("ADMIN")]
    public void SaleStockPermission_AllowsEveryCurrentEmployeeProfile(string profile)
    {
        Assert.True(SaleStockReservationPermission.IsAllowedProfile(profile));
    }

    [Theory]
    [InlineData("TECHNICIAN")]
    [InlineData("INVALID")]
    [InlineData(null)]
    public void SaleStockPermission_RejectsLegacyOrUnknownProfiles(string? profile)
    {
        Assert.False(SaleStockReservationPermission.IsAllowedProfile(profile));
    }

    private static ReserveSaleStockCommand ValidReserveCommand() => new(
        1001, 2001, 2,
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

    private sealed class CapturingRepository : ISaleStockReservationRepository
    {
        public ReserveSaleStockCommand? ReserveCommand { get; private set; }
        public ReleaseSaleStockCommand? ReleaseCommand { get; private set; }
        public ValidatedEmployee? Actor { get; private set; }

        public Task<SaleStockReservationResult> ReserveAsync(
            ReserveSaleStockCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            ReserveCommand = command;
            Actor = actor;
            return Task.FromResult(new SaleStockReservationResult(
                command.SaleId.ToString(), command.SaleItemId.ToString(), 2, 2, 3, "3001", "4001"));
        }

        public Task<SaleStockReservationResult> ReleaseAsync(
            ReleaseSaleStockCommand command,
            ValidatedEmployee actor,
            CancellationToken cancellationToken = default)
        {
            ReleaseCommand = command;
            Actor = actor;
            return Task.FromResult(new SaleStockReservationResult(
                command.SaleId.ToString(), command.SaleItemId.ToString(), 0, 1, 4,
                ReleasedQuantity: command.Quantity));
        }
    }
}
