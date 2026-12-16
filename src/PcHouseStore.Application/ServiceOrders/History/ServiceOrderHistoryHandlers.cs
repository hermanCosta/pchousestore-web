using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.Application.ServiceOrders.History;

public interface IServiceOrderHistoryQueryValidator
{
    IReadOnlyList<ServiceOrderHistoryValidationError> Validate(ServiceOrderHistoryQuery query);
}

public interface IServiceOrderHistoryNoteValidator
{
    IReadOnlyList<ServiceOrderHistoryValidationError> Validate(AddServiceOrderHistoryNoteCommand command);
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

public sealed class ServiceOrderHistoryNoteValidator : IServiceOrderHistoryNoteValidator
{
    public IReadOnlyList<ServiceOrderHistoryValidationError> Validate(AddServiceOrderHistoryNoteCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var errors = new List<ServiceOrderHistoryValidationError>();
        if (command.ServiceOrderId <= 0)
            errors.Add(new(nameof(command.ServiceOrderId), "must_be_positive", "ServiceOrderId must be positive."));
        if (string.IsNullOrWhiteSpace(command.Description))
            errors.Add(new(nameof(command.Description), "required", "A History note requires text."));
        else if (command.Description.Trim().Length > 1000)
            errors.Add(new(nameof(command.Description), "too_long", "History notes must not exceed 1000 characters."));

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
        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new UnauthorizedAccessException("The authenticated ShopSession context is invalid.");

        var page = await repository.GetPageAsync(
            query.ServiceOrderId,
            shopSession.CompanyId,
            shopSession.ShopId,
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

public sealed class ServiceOrderHistoryNoteCommandHandler(
    IServiceOrderHistoryRepository repository,
    IShopSessionContext shopSession,
    IEmployeeCredentialChallengeValidator employeeValidator,
    IServiceOrderHistoryNoteValidator validator,
    TimeProvider timeProvider) : IServiceOrderHistoryNoteCommandHandler
{
    public async Task HandleAsync(
        AddServiceOrderHistoryNoteCommand command,
        CancellationToken cancellationToken = default)
    {
        var errors = validator.Validate(command);
        if (errors.Count > 0)
        {
            var missingCredentials = errors.Any(error => error.Field == nameof(command.EmployeeCredentials));
            throw new ServiceOrderHistoryNoteException(
                missingCredentials ? "invalid_employee_credentials" : "invalid_request",
                missingCredentials ? "Fresh employee credentials are required." : "The History note request is invalid.",
                missingCredentials ? 401 : 422,
                errors);
        }

        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new ServiceOrderHistoryNoteException("shop_session_required", "An active ShopSession is required.", 401);

        ValidatedEmployee employee;
        try
        {
            employee = await employeeValidator.ValidateAsync(
                command.EmployeeCredentials!,
                shopSession.CompanyId,
                EmployeeProtectedOperation.ServiceOrderHistoryNote,
                cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new ServiceOrderHistoryNoteException(exception.Code, exception.Message, exception.StatusCode);
        }

        if (!await repository.IsOrderInActiveShopAsync(
                command.ServiceOrderId,
                shopSession.CompanyId,
                shopSession.ShopId,
                cancellationToken))
            throw new ServiceOrderHistoryNoteException(
                "service_order_not_found",
                "The ServiceOrder is not available in the active Shop.",
                404);

        var description = command.Description.Trim();
        repository.StageAppend(new ServiceOrderHistoryAppendData(
            shopSession.CompanyId,
            command.ServiceOrderId,
            shopSession.ShopId,
            employee.EmployeeId,
            employee.EmployeeNameSnapshot,
            "MANUAL_NOTE",
            description,
            timeProvider.GetUtcNow().UtcDateTime,
            null));
    }
}
