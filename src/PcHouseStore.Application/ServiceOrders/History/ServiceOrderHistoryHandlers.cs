using PcHouseStore.Application.Security;

namespace PcHouseStore.Application.ServiceOrders.History;

public interface IServiceOrderHistoryQueryValidator
{
    IReadOnlyList<ServiceOrderHistoryValidationError> Validate(ServiceOrderHistoryQuery query);
}

public interface IServiceOrderHistoryAppendValidator
{
    IReadOnlyList<ServiceOrderHistoryValidationError> Validate(AppendServiceOrderHistoryEntryCommand command);
}

public sealed class ServiceOrderHistoryQueryValidator : IServiceOrderHistoryQueryValidator
{
    public IReadOnlyList<ServiceOrderHistoryValidationError> Validate(ServiceOrderHistoryQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var errors = new List<ServiceOrderHistoryValidationError>();
        if (query.ServiceOrderId <= 0)
            errors.Add(new(nameof(query.ServiceOrderId), "must_be_positive", "ServiceOrderId must be positive."));

        var filters = query.Filters;
        if (filters?.EmployeeId is <= 0)
            errors.Add(new("employeeId", "must_be_positive", "EmployeeId must be positive."));
        if (filters?.ShopId is <= 0)
            errors.Add(new("shopId", "must_be_positive", "ShopId must be positive."));
        if (filters?.FromDate is DateOnly from && filters.ToDate is DateOnly to && to < from)
            errors.Add(new("toDate", "before_from_date", "ToDate must not precede FromDate."));

        return errors;
    }
}

public sealed class ServiceOrderHistoryAppendValidator : IServiceOrderHistoryAppendValidator
{
    public IReadOnlyList<ServiceOrderHistoryValidationError> Validate(AppendServiceOrderHistoryEntryCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var errors = new List<ServiceOrderHistoryValidationError>();
        if (command.ServiceOrderId <= 0)
            errors.Add(new(nameof(command.ServiceOrderId), "must_be_positive", "ServiceOrderId must be positive."));
        if (string.IsNullOrWhiteSpace(command.EntryType))
            errors.Add(new(nameof(command.EntryType), "required", "EntryType is required."));
        else if (command.EntryType.Trim().Length > 40)
            errors.Add(new(nameof(command.EntryType), "too_long", "EntryType must not exceed 40 characters."));

        if (command.CorrectsHistoryEntryId is <= 0)
            errors.Add(new(nameof(command.CorrectsHistoryEntryId), "must_be_positive", "Correction target must be positive."));

        var isManualNote = string.Equals(command.EntryType?.Trim(), "MANUAL_NOTE", StringComparison.OrdinalIgnoreCase);
        if (isManualNote || command.CorrectsHistoryEntryId.HasValue)
        {
            if (string.IsNullOrWhiteSpace(command.Description))
                errors.Add(new(nameof(command.Description), "required", "Manual notes and corrections require text."));
            else if (command.Description.Trim().Length > 1000)
                errors.Add(new(nameof(command.Description), "too_long", "Manual notes and corrections must not exceed 1000 characters."));
        }

        if (command.EmployeeCredentials is null ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
            string.IsNullOrEmpty(command.EmployeeCredentials.Password))
            errors.Add(new(nameof(command.EmployeeCredentials), "required", "Fresh employee credentials are required."));

        return errors;
    }
}

public sealed class ServiceOrderHistoryQueryHandler(
    IServiceOrderHistoryRepository repository,
    IShopSessionContext shopSession,
    IServiceOrderHistoryQueryValidator validator) : IServiceOrderHistoryQueryHandler
{
    public async Task<ServiceOrderHistoryPageDto> HandleAsync(
        ServiceOrderHistoryQuery query,
        CancellationToken cancellationToken = default)
    {
        var errors = validator.Validate(query);
        if (errors.Count > 0) throw new ServiceOrderHistoryValidationException(errors);
        if (shopSession.CompanyId <= 0)
            throw new InvalidOperationException("The authenticated ShopSession Company context is invalid.");

        var page = await repository.GetPageAsync(
            query.ServiceOrderId,
            shopSession.CompanyId,
            query.Filters,
            query.Cursor,
            cancellationToken);

        return new ServiceOrderHistoryPageDto(page.Items.Select(ToDto).ToArray(), page.NextCursor);
    }

    private static ServiceOrderHistoryEntryDto ToDto(ServiceOrderHistoryReadEntry entry) => new(
        entry.Id,
        entry.EntryType,
        entry.Description,
        entry.EmployeeName,
        entry.ShopName,
        entry.CreatedAtUtc,
        entry.IsContextOnly,
        entry.Corrections.Select(ToDto).ToArray());
}

public sealed class ServiceOrderHistoryCommandHandler(
    IServiceOrderHistoryRepository repository,
    IShopSessionContext shopSession,
    IEmployeeCredentialChallengeValidator employeeValidator,
    IServiceOrderHistoryAppendValidator validator,
    TimeProvider timeProvider) : IServiceOrderHistoryCommandHandler
{
    public async Task HandleAsync(
        AppendServiceOrderHistoryEntryCommand command,
        CancellationToken cancellationToken = default)
    {
        var errors = validator.Validate(command);
        if (errors.Count > 0) throw new ServiceOrderHistoryValidationException(errors);
        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new InvalidOperationException("The authenticated ShopSession context is invalid.");

        var employee = await employeeValidator.ValidateAsync(
            command.EmployeeCredentials,
            shopSession.CompanyId,
            EmployeeProtectedOperation.ServiceOrderHistoryMutation,
            cancellationToken);

        if (!await repository.IsOrderInActiveShopAsync(
                command.ServiceOrderId,
                shopSession.CompanyId,
                shopSession.ShopId,
                cancellationToken))
            throw new ServiceOrderHistoryValidationException(
            [new("serviceOrderId", "not_found", "The ServiceOrder is not available in the active Shop.")]);

        var description = command.Description.Trim();
        repository.StageAppend(new ServiceOrderHistoryAppendData(
            shopSession.CompanyId,
            command.ServiceOrderId,
            shopSession.ShopId,
            employee.EmployeeId,
            employee.EmployeeNameSnapshot,
            command.EntryType.Trim().ToUpperInvariant(),
            description,
            timeProvider.GetUtcNow().UtcDateTime,
            null,
            command.CorrectsHistoryEntryId));
    }
}
