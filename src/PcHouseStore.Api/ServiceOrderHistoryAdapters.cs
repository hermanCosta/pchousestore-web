using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.Sales.Delivery;
using PcHouseStore.Application.Sales.Cancellation;
using PcHouseStore.Application.Stock.Transfers;
using PcHouseStore.Application.ServiceOrders.Creation;
using PcHouseStore.Application.ServiceOrders.Edit;
using PcHouseStore.Application.ServiceOrders.MarkNotFixed;
using PcHouseStore.Application.ServiceOrders.MarkFixed;
using PcHouseStore.Application.ServiceOrders.Cancellation;
using PcHouseStore.Application.ServiceOrders.Pickup;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.Api;

/// <summary>Reads scope from claims issued by the authenticated ShopSession flow and checked by API middleware.</summary>
public sealed class AuthenticatedShopSessionContext(IHttpContextAccessor httpContextAccessor) : IShopSessionContext
{
    public long CompanyId => ReadPositiveClaim("company_id");
    public long ShopId => ReadPositiveClaim("shop_id");

    private long ReadPositiveClaim(string claimType)
    {
        var principal = httpContextAccessor.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true ||
            !long.TryParse(principal.FindFirstValue("shop_session_id"), out var sessionId) || sessionId <= 0 ||
            !long.TryParse(principal.FindFirstValue(claimType), out var value) || value <= 0)
            throw new UnauthorizedAccessException("A valid authenticated ShopSession is required.");

        return value;
    }
}

/// <summary>Adapts Employee Management's direct credential verifier for employee-protected domain commands.</summary>
public sealed class EmployeeManagementHistoryNoteValidator(
    IHttpContextAccessor httpContextAccessor,
    PcHouseStoreDbContext dbContext,
    IPasswordHasher<EmployeeRecord> passwordHasher,
    IShopSessionContext shopSessionContext) : IEmployeeCredentialChallengeValidator
{
    public async Task<ValidatedEmployee> ValidateAsync(
        EmployeeCredentialChallenge challenge,
        long companyId,
        EmployeeProtectedOperation operation,
        CancellationToken cancellationToken = default)
    {
        if (operation is not (EmployeeProtectedOperation.ServiceOrderPayment or EmployeeProtectedOperation.ServiceOrderHistoryNote or
            EmployeeProtectedOperation.ServiceOrderCreate or EmployeeProtectedOperation.ServiceOrderEdit or EmployeeProtectedOperation.ServiceOrderStartWork or
            EmployeeProtectedOperation.ServiceOrderDiagnosis or EmployeeProtectedOperation.ServiceOrderMarkNotFixed or
            EmployeeProtectedOperation.ServiceOrderMarkFixed or EmployeeProtectedOperation.ServiceOrderCancel or
            EmployeeProtectedOperation.ServiceOrderPickup or EmployeeProtectedOperation.ServiceOrderPartStock or
            EmployeeProtectedOperation.PartsToBuyManualEntry or EmployeeProtectedOperation.SaleCreate or
            EmployeeProtectedOperation.SaleStock or EmployeeProtectedOperation.SalePayment or
            EmployeeProtectedOperation.SaleDelivery or EmployeeProtectedOperation.SaleCancellation or
            EmployeeProtectedOperation.ServiceDepositCreate or
            EmployeeProtectedOperation.ServiceDepositReceipt or
            EmployeeProtectedOperation.ServiceDepositApply or
            EmployeeProtectedOperation.ServiceDepositForfeit or
            EmployeeProtectedOperation.DailyCashOpen or
            EmployeeProtectedOperation.DailyCashMovement or
            EmployeeProtectedOperation.DailyCashClose or
            EmployeeProtectedOperation.DailyCashCorrection or
            EmployeeProtectedOperation.PaymentRefundCreate or
            EmployeeProtectedOperation.PaymentRefundSettle or
            EmployeeProtectedOperation.PaymentRefundVoid or
            EmployeeProtectedOperation.FinancialReconciliationRun or
            EmployeeProtectedOperation.StockTransferCreate or
            EmployeeProtectedOperation.StockTransferDispatch or
            EmployeeProtectedOperation.StockTransferReceive or
            EmployeeProtectedOperation.StockTransferDiscrepancyRegister or
            EmployeeProtectedOperation.StockTransferDiscrepancyResolve or
            EmployeeProtectedOperation.RefurbishedUnitRegister or
            EmployeeProtectedOperation.RefurbishedUnitInspect or
            EmployeeProtectedOperation.RefurbishedUnitImageUpload or
            EmployeeProtectedOperation.RefurbishedUnitImageView))
            throw new ArgumentOutOfRangeException(nameof(operation));

        var context = httpContextAccessor.HttpContext;
        if (context?.User.Identity?.IsAuthenticated != true ||
            companyId <= 0 || shopSessionContext.CompanyId != companyId || shopSessionContext.ShopId <= 0)
            throw new EmployeeCredentialChallengeException("shop_session_required", "A valid authenticated ShopSession is required.", 401);

        if (challenge is null || string.IsNullOrWhiteSpace(challenge.EmployeeCode) || string.IsNullOrWhiteSpace(challenge.Password))
            ThrowInvalidEmployeeCredentials(operation);

        var authentication = await EmployeeAdministrationEndpoints.AuthenticateEmployeeAsync(
            new EmployeeChallengeRequest(challenge!.EmployeeCode, challenge.Password),
            context.User,
            dbContext,
            passwordHasher,
            context,
            cancellationToken,
            managerOnly: false,
            allowMandatoryPasswordChange: false);

        if (authentication.Error is not null || authentication.Employee is not { } employee)
        {
            var statusCode = (authentication.Error as IStatusCodeHttpResult)?.StatusCode ?? 401;
            throw new EmployeeCredentialChallengeException(
                statusCode == 403 ? "action_not_permitted" : "invalid_employee_credentials",
                statusCode == 403 ? "The employee is not permitted to perform this action." : "Employee credentials are invalid.", statusCode);
        }

        var profile = await dbContext.EmployeeRoleAssignments.AsNoTracking()
            .Where(assignment => assignment.CompanyId == companyId &&
                                 assignment.EmployeeId == employee.Id &&
                                 assignment.IsActive)
            .Select(assignment => assignment.RoleCode)
            .SingleOrDefaultAsync(cancellationToken);
        var allowed = operation switch
        {
            EmployeeProtectedOperation.ServiceOrderHistoryNote => ServiceOrderHistoryNotePermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.ServiceOrderCreate => ServiceOrderCreatePermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.ServiceOrderEdit => ServiceOrderEditPermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.ServiceOrderStartWork => ServiceOrderStartWorkPermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.ServiceOrderDiagnosis => ServiceOrderDiagnosisPermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.ServiceOrderMarkNotFixed => ServiceOrderMarkNotFixedPermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.ServiceOrderMarkFixed => ServiceOrderMarkFixedPermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.ServiceOrderCancel => ServiceOrderCancellationPermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.ServiceOrderPartStock => ServiceOrderPartStockPermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.ServiceOrderPickup => ServiceOrderPickupPermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.PartsToBuyManualEntry => PartsToBuyManualEntryPermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.SaleCreate => SaleCreatePermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.SaleStock => SaleStockPermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.ServiceOrderPayment => ServiceOrderPaymentPermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.SalePayment => SalePaymentPermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.SaleDelivery => SaleDeliveryPermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.SaleCancellation => SaleCancellationPermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.ServiceDepositCreate => ServiceDepositCreatePermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.ServiceDepositReceipt => ServiceDepositReceiptPermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.ServiceDepositApply => ServiceDepositApplyPermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.ServiceDepositForfeit => ServiceDepositForfeitPermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.DailyCashOpen or
            EmployeeProtectedOperation.DailyCashClose or
            EmployeeProtectedOperation.DailyCashCorrection => DailyCashPermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.PaymentRefundCreate or
            EmployeeProtectedOperation.PaymentRefundSettle or
            EmployeeProtectedOperation.PaymentRefundVoid => PaymentRefundPermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.DailyCashMovement => CashMovementPermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.FinancialReconciliationRun => FinancialReconciliationPermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.StockTransferCreate => StockTransferCreatePermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.StockTransferDispatch => StockTransferDispatchPermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.StockTransferReceive => StockTransferReceivePermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.StockTransferDiscrepancyRegister => StockTransferDiscrepancyRegisterPermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.StockTransferDiscrepancyResolve => StockTransferDiscrepancyResolvePermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.RefurbishedUnitRegister => RefurbishedUnitRegisterPermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.RefurbishedUnitInspect => RefurbishedUnitInspectPermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.RefurbishedUnitImageUpload => RefurbishedUnitImageUploadPermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.RefurbishedUnitImageView => RefurbishedUnitImageViewPermission.IsAllowedProfile(profile),
            _ => false
        };
        if (!allowed)
            throw new EmployeeCredentialChallengeException("action_not_permitted", "The employee is not permitted to perform this action.", 403);

        var name = employee.PersonId is long personId
            ? await dbContext.People.AsNoTracking()
                .Where(person => person.Id == personId && person.CompanyId == companyId)
                .Select(person => (person.FirstName + " " + person.LastName).Trim())
                .SingleOrDefaultAsync(cancellationToken)
            : null;
        if (string.IsNullOrWhiteSpace(name))
            throw new EmployeeCredentialChallengeException("action_not_permitted", "The employee cannot be identified for attribution.", 403);

        return new ValidatedEmployee(employee.Id, name, profile!);
    }

    private static void ThrowInvalidEmployeeCredentials(EmployeeProtectedOperation operation) =>
        throw new EmployeeCredentialChallengeException("invalid_employee_credentials", "Employee credentials are invalid.", 401);
}

public static class ServiceOrderHistoryAdapterRegistration
{
    public static IServiceCollection AddServiceOrderHistoryAdapters(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.TryAddScoped<IShopSessionContext, AuthenticatedShopSessionContext>();
        services.TryAddScoped<IEmployeeCredentialChallengeValidator, EmployeeManagementHistoryNoteValidator>();
        return services;
    }
}
