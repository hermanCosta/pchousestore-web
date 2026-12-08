using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.History;

namespace PcHouseStore.UnitTests;

public sealed class ServiceOrderHistoryApplicationTests
{
    [Fact]
    public void QueryValidatorRejectsInvalidScopeAndDateRange()
    {
        var validator = new ServiceOrderHistoryQueryValidator();

        var errors = validator.Validate(new ServiceOrderHistoryQuery(
            0,
            new ServiceOrderHistoryFilter(EmployeeId: -1, ShopId: 0, FromDate: new DateOnly(2026, 5, 2), ToDate: new DateOnly(2026, 5, 1))));

        Assert.Contains(errors, error => error.Field == nameof(ServiceOrderHistoryQuery.ServiceOrderId));
        Assert.Contains(errors, error => error.Field == "employeeId");
        Assert.Contains(errors, error => error.Field == "shopId");
        Assert.Contains(errors, error => error.Field == "toDate");
    }

    [Fact]
    public void AppendValidatorRequiresManualTextAndLimitsItsLength()
    {
        var validator = new ServiceOrderHistoryAppendValidator();
        var credentials = new EmployeeCredentialChallenge("operator", "secret");

        var blankNote = validator.Validate(new AppendServiceOrderHistoryEntryCommand(10, "MANUAL_NOTE", "  ", credentials));
        var longCorrection = validator.Validate(new AppendServiceOrderHistoryEntryCommand(
            10, "CORRECTION", new string('x', 1001), credentials, CorrectsHistoryEntryId: 4));

        Assert.Contains(blankNote, error => error.Field == nameof(AppendServiceOrderHistoryEntryCommand.Description));
        Assert.Contains(longCorrection, error => error.Field == nameof(AppendServiceOrderHistoryEntryCommand.Description));
        Assert.DoesNotContain(validator.Validate(new AppendServiceOrderHistoryEntryCommand(
            10, "MANUAL_NOTE", "  note  ", credentials)), error => error.Field == nameof(AppendServiceOrderHistoryEntryCommand.Description));
    }

    [Fact]
    public async Task QueryHandlerPreservesContextMarkersAndUsesServerCompany()
    {
        var repository = new FakeHistoryRepository
        {
            Page = new ServiceOrderHistoryReadPage(
                [
                    new ServiceOrderHistoryReadEntry(
                        6, "MANUAL_NOTE", "text", "Employee", "Shop", DateTime.SpecifyKind(new DateTime(2026, 12, 8), DateTimeKind.Utc),
                        true,
                        [new ServiceOrderHistoryReadEntry(
                            7, "CORRECTION", "reply", "Employee", "Shop", DateTime.SpecifyKind(new DateTime(2026, 12, 9), DateTimeKind.Utc),
                            false, [])]),
                    new ServiceOrderHistoryReadEntry(
                        8, "TARGET", "root match", "Employee", "Shop", DateTime.SpecifyKind(new DateTime(2026, 12, 10), DateTimeKind.Utc),
                        false,
                        [new ServiceOrderHistoryReadEntry(
                            9, "CORRECTION", "descendant", "Employee", "Shop", DateTime.SpecifyKind(new DateTime(2026, 12, 11), DateTimeKind.Utc),
                            true, [])])
                ],
                "opaque")
        };
        var handler = new ServiceOrderHistoryQueryHandler(repository, new FakeShopSession(42, 3), new ServiceOrderHistoryQueryValidator());

        var result = await handler.HandleAsync(new ServiceOrderHistoryQuery(77));

        Assert.Equal(42, repository.LastCompanyId);
        Assert.Equal("opaque", result.NextCursor);
        Assert.Equal(2, result.Items.Count);
        var contextualParent = result.Items[0];
        Assert.Equal("Employee", contextualParent.EmployeeName);
        Assert.True(contextualParent.IsContextOnly);
        var matchingCorrection = Assert.Single(contextualParent.Corrections);
        Assert.False(matchingCorrection.IsContextOnly);
        var directRoot = result.Items[1];
        Assert.False(directRoot.IsContextOnly);
        Assert.True(Assert.Single(directRoot.Corrections).IsContextOnly);
        Assert.Contains(typeof(ServiceOrderHistoryEntryDto).GetProperties(), property => property.Name == "IsContextOnly");
        Assert.DoesNotContain(typeof(ServiceOrderHistoryEntryDto).GetProperties(), property => property.Name == "MetadataJson");
    }

    [Fact]
    public async Task AppendHandlerUsesAuthenticatedScopeAndStagesWithoutCommitting()
    {
        var repository = new FakeHistoryRepository { OrderIsInActiveShop = true };
        var employeeValidator = new FakeEmployeeValidator();
        var now = new DateTimeOffset(2026, 12, 8, 12, 30, 0, TimeSpan.Zero);
        var handler = new ServiceOrderHistoryCommandHandler(
            repository,
            new FakeShopSession(42, 3),
            employeeValidator,
            new ServiceOrderHistoryAppendValidator(),
            new FixedTimeProvider(now));

        await handler.HandleAsync(new AppendServiceOrderHistoryEntryCommand(
            77,
            "MANUAL_NOTE",
            "  customer requested a call  ",
            new EmployeeCredentialChallenge("operator", "secret")));

        Assert.Equal(42, employeeValidator.CompanyId);
        Assert.Equal(EmployeeProtectedOperation.ServiceOrderHistoryMutation, employeeValidator.Operation);
        Assert.Equal(42, repository.Staged!.CompanyId);
        Assert.Equal(3, repository.Staged.ShopId);
        Assert.Equal(8, repository.Staged.EmployeeId);
        Assert.Equal("Employee Snapshot", repository.Staged.EmployeeNameSnapshot);
        Assert.Equal("customer requested a call", repository.Staged.Description);
        Assert.Equal(now.UtcDateTime, repository.Staged.CreatedAtUtc);
        Assert.Null(repository.Staged.Source);
    }

    [Fact]
    public async Task AppendHandlerRejectsOrderOutsideActiveShopBeforeStaging()
    {
        var repository = new FakeHistoryRepository { OrderIsInActiveShop = false };
        var handler = new ServiceOrderHistoryCommandHandler(
            repository,
            new FakeShopSession(42, 3),
            new FakeEmployeeValidator(),
            new ServiceOrderHistoryAppendValidator(),
            new FixedTimeProvider(DateTimeOffset.UtcNow));

        await Assert.ThrowsAsync<ServiceOrderHistoryValidationException>(() => handler.HandleAsync(
            new AppendServiceOrderHistoryEntryCommand(77, "MANUAL_NOTE", "note", new EmployeeCredentialChallenge("operator", "secret"))));
        Assert.Null(repository.Staged);
    }

    [Fact]
    public async Task AppendHandlerRejectsInvalidEmployeeCredentialsBeforeStaging()
    {
        var repository = new FakeHistoryRepository { OrderIsInActiveShop = true };
        var handler = new ServiceOrderHistoryCommandHandler(
            repository,
            new FakeShopSession(42, 3),
            new RejectingEmployeeValidator(),
            new ServiceOrderHistoryAppendValidator(),
            new FixedTimeProvider(DateTimeOffset.UtcNow));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => handler.HandleAsync(
            new AppendServiceOrderHistoryEntryCommand(77, "MANUAL_NOTE", "note", new EmployeeCredentialChallenge("operator", "wrong"))));
        Assert.Null(repository.Staged);
    }

    private sealed class FakeHistoryRepository : IServiceOrderHistoryRepository
    {
        public ServiceOrderHistoryReadPage Page { get; init; } = new([], null);
        public long LastCompanyId { get; private set; }
        public bool OrderIsInActiveShop { get; init; }
        public ServiceOrderHistoryAppendData? Staged { get; private set; }

        public Task<ServiceOrderHistoryReadPage> GetPageAsync(long serviceOrderId, long companyId, ServiceOrderHistoryFilter? filters = null, string? cursor = null, CancellationToken cancellationToken = default)
        {
            LastCompanyId = companyId;
            return Task.FromResult(Page);
        }

        public Task<bool> IsOrderInActiveShopAsync(long serviceOrderId, long companyId, long shopId, CancellationToken cancellationToken = default) =>
            Task.FromResult(OrderIsInActiveShop);

        public void StageAppend(ServiceOrderHistoryAppendData entry) => Staged = entry;
    }

    private sealed class FakeShopSession(long companyId, long shopId) : IShopSessionContext
    {
        public long CompanyId { get; } = companyId;
        public long ShopId { get; } = shopId;
    }

    private sealed class FakeEmployeeValidator : IEmployeeCredentialChallengeValidator
    {
        public long CompanyId { get; private set; }
        public EmployeeProtectedOperation Operation { get; private set; }

        public Task<ValidatedEmployee> ValidateAsync(EmployeeCredentialChallenge challenge, long companyId, EmployeeProtectedOperation operation, CancellationToken cancellationToken = default)
        {
            CompanyId = companyId;
            Operation = operation;
            return Task.FromResult(new ValidatedEmployee(8, "Employee Snapshot", "EMPLOYEE"));
        }
    }

    private sealed class RejectingEmployeeValidator : IEmployeeCredentialChallengeValidator
    {
        public Task<ValidatedEmployee> ValidateAsync(EmployeeCredentialChallenge challenge, long companyId, EmployeeProtectedOperation operation, CancellationToken cancellationToken = default) =>
            throw new UnauthorizedAccessException("Invalid employee credentials.");
    }

    private sealed class FixedTimeProvider(DateTimeOffset value) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => value;
    }
}
