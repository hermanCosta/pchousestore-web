using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.Application.PartsToBuy;

public sealed record CreateManualPartsToBuyEntryCommand(
    long? ProductCatalogItemId,
    string? Description,
    int Quantity,
    string[]? ReferenceUrls,
    EmployeeCredentialChallenge? EmployeeCredentials);

public sealed record UpdateManualPartsToBuyEntryCommand(
    long EntryId,
    long? ProductCatalogItemId,
    string? Description,
    int Quantity,
    string[]? ReferenceUrls,
    EmployeeCredentialChallenge? EmployeeCredentials);

public sealed record DeleteManualPartsToBuyEntryCommand(
    long EntryId,
    EmployeeCredentialChallenge? EmployeeCredentials);

public sealed record ManualPartsToBuyEntryDto(
    string Id,
    string? ProductCatalogItemId,
    string? ProductName,
    string? Description,
    int Quantity,
    IReadOnlyList<string> ReferenceUrls,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc);

public sealed class ManualPartsToBuyEntryException(string code, string message, int statusCode)
    : Exception(message)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}

public interface IManualPartsToBuyEntryRepository
{
    Task<ManualPartsToBuyEntryDto> CreateAsync(
        CreateManualPartsToBuyEntryCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);

    Task<ManualPartsToBuyEntryDto> UpdateAsync(
        UpdateManualPartsToBuyEntryCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(
        DeleteManualPartsToBuyEntryCommand command,
        ValidatedEmployee actor,
        CancellationToken cancellationToken = default);
}

public interface IManualPartsToBuyEntryCommandHandler
{
    Task<ManualPartsToBuyEntryDto> CreateAsync(
        CreateManualPartsToBuyEntryCommand command,
        CancellationToken cancellationToken = default);

    Task<ManualPartsToBuyEntryDto> UpdateAsync(
        UpdateManualPartsToBuyEntryCommand command,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(
        DeleteManualPartsToBuyEntryCommand command,
        CancellationToken cancellationToken = default);
}

public sealed class ManualPartsToBuyEntryCommandHandler(
    IEmployeeCredentialChallengeValidator employeeValidator,
    IManualPartsToBuyEntryRepository repository,
    IShopSessionContext shopSession) : IManualPartsToBuyEntryCommandHandler
{
    public Task<ManualPartsToBuyEntryDto> CreateAsync(
        CreateManualPartsToBuyEntryCommand command,
        CancellationToken cancellationToken = default)
    {
        ValidateCommon(command.ProductCatalogItemId, command.Description, command.Quantity, command.EmployeeCredentials);
        return ExecuteAsync(command.EmployeeCredentials!,
            actor => repository.CreateAsync(command, actor, cancellationToken), cancellationToken);
    }

    public Task<ManualPartsToBuyEntryDto> UpdateAsync(
        UpdateManualPartsToBuyEntryCommand command,
        CancellationToken cancellationToken = default)
    {
        if (command.EntryId <= 0)
            throw InvalidRequest("EntryId must be a positive identifier.");
        ValidateCommon(command.ProductCatalogItemId, command.Description, command.Quantity, command.EmployeeCredentials);
        return ExecuteAsync(command.EmployeeCredentials!,
            actor => repository.UpdateAsync(command, actor, cancellationToken), cancellationToken);
    }

    public Task DeleteAsync(
        DeleteManualPartsToBuyEntryCommand command,
        CancellationToken cancellationToken = default)
    {
        if (command.EntryId <= 0)
            throw InvalidRequest("EntryId must be a positive identifier.");
        if (command.EmployeeCredentials is null ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            throw new ManualPartsToBuyEntryException("invalid_employee_credentials",
                "Fresh employee credentials are required.", 401);
        return ExecuteAsync(command.EmployeeCredentials,
            async actor =>
            {
                await repository.DeleteAsync(command, actor, cancellationToken);
                return new ManualPartsToBuyEntryDto(command.EntryId.ToString(), null, null, null, 0, [], default, default);
            }, cancellationToken);
    }

    private async Task<T> ExecuteAsync<T>(
        EmployeeCredentialChallenge credentials,
        Func<ValidatedEmployee, Task<T>> action,
        CancellationToken cancellationToken)
    {
        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new ManualPartsToBuyEntryException("shop_session_required", "An active ShopSession is required.", 401);

        try
        {
            var actor = await employeeValidator.ValidateAsync(
                credentials, shopSession.CompanyId,
                EmployeeProtectedOperation.PartsToBuyManualEntry, cancellationToken);
            return await action(actor);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new ManualPartsToBuyEntryException(exception.Code, exception.Message, exception.StatusCode);
        }
    }

    private static void ValidateCommon(
        long? productCatalogItemId,
        string? description,
        int quantity,
        EmployeeCredentialChallenge? credentials)
    {
        if (productCatalogItemId is <= 0)
            throw InvalidRequest("ProductCatalogItemId must be a positive identifier when supplied.");
        if (productCatalogItemId is null && string.IsNullOrWhiteSpace(description))
            throw InvalidRequest("Choose a Product or enter a free-text part description.");
        if (quantity <= 0)
            throw InvalidRequest("Quantity must be a positive whole number.");
        if (credentials is null || string.IsNullOrWhiteSpace(credentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(credentials.Password))
            throw new ManualPartsToBuyEntryException("invalid_employee_credentials",
                "Fresh employee credentials are required.", 401);
    }

    private static ManualPartsToBuyEntryException InvalidRequest(string message) =>
        new("invalid_request", message, 400);
}
