using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;

namespace PcHouseStore.Application.Finance.Reconciliation;

public sealed record RunServiceOrderBalanceReconciliationCommand(EmployeeCredentialChallenge? EmployeeCredentials);

public sealed record FinancialReconciliationFindingDto(
    string CheckCode, string Severity, string AggregateType, string AggregateId,
    decimal? ExpectedAmount, decimal? ObservedAmount, long? ExpectedQuantity, long? ObservedQuantity,
    string? CurrencyCode, string Message);

public sealed record FinancialReconciliationRunDto(
    long Id, DateOnly BusinessDate, string Trigger, string Status, DateTime StartedAt,
    DateTime CompletedAt, int ErrorCount, IReadOnlyList<FinancialReconciliationFindingDto> Findings);

public interface IFinancialReconciliationRepository
{
    Task<FinancialReconciliationRunDto> RunServiceOrderBalanceCheckAsync(
        ValidatedEmployee actor, CancellationToken cancellationToken = default);
}

public interface IFinancialReconciliationCommandHandler
{
    Task<FinancialReconciliationRunDto> RunServiceOrderBalanceCheckAsync(
        RunServiceOrderBalanceReconciliationCommand command, CancellationToken cancellationToken = default);
}

public sealed class FinancialReconciliationException(
    string code, string message, int statusCode, Exception? innerException = null)
    : Exception(message, innerException)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}

public sealed class FinancialReconciliationCommandHandler(
    IEmployeeCredentialChallengeValidator employeeValidator,
    IShopSessionContext shopSession,
    IFinancialReconciliationRepository repository) : IFinancialReconciliationCommandHandler
{
    public async Task<FinancialReconciliationRunDto> RunServiceOrderBalanceCheckAsync(
        RunServiceOrderBalanceReconciliationCommand command, CancellationToken cancellationToken = default)
    {
        if (command.EmployeeCredentials is null ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.EmployeeCode) ||
            string.IsNullOrWhiteSpace(command.EmployeeCredentials.Password))
            throw new FinancialReconciliationException(
                "employee_credentials_required", "Fresh MANAGER or ADMIN credentials are required.", 400);

        if (shopSession.CompanyId <= 0 || shopSession.ShopId <= 0)
            throw new FinancialReconciliationException("shop_session_required", "An active ShopSession is required.", 401);

        try
        {
            var actor = await employeeValidator.ValidateAsync(
                command.EmployeeCredentials, shopSession.CompanyId,
                EmployeeProtectedOperation.FinancialReconciliationRun, cancellationToken);
            return await repository.RunServiceOrderBalanceCheckAsync(actor, cancellationToken);
        }
        catch (EmployeeCredentialChallengeException exception)
        {
            throw new FinancialReconciliationException(exception.Code, exception.Message, exception.StatusCode, exception);
        }
    }
}
