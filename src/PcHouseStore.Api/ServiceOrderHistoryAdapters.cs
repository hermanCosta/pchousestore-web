using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;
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

/// <summary>Adapts the established Employee Management credential verifier for the ServiceOrder History note action.</summary>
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
        if (operation is not (EmployeeProtectedOperation.ServiceOrderHistoryNote or EmployeeProtectedOperation.ServiceOrderCreate or EmployeeProtectedOperation.ServiceOrderStartWork or EmployeeProtectedOperation.ServiceOrderDiagnosis))
            throw new ArgumentOutOfRangeException(nameof(operation));

        var context = httpContextAccessor.HttpContext;
        if (context?.User.Identity?.IsAuthenticated != true ||
            companyId <= 0 || shopSessionContext.CompanyId != companyId || shopSessionContext.ShopId <= 0)
        {
            if (operation == EmployeeProtectedOperation.ServiceOrderHistoryNote)
                throw new UnauthorizedAccessException("A valid authenticated ShopSession is required.");
            throw new EmployeeCredentialChallengeException("shop_session_required", "A valid authenticated ShopSession is required.", 401);
        }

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
            if (operation == EmployeeProtectedOperation.ServiceOrderHistoryNote)
                throw new UnauthorizedAccessException("Employee credentials are invalid or the employee is not permitted.");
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
            EmployeeProtectedOperation.ServiceOrderStartWork => ServiceOrderStartWorkPermission.IsAllowedProfile(profile),
            EmployeeProtectedOperation.ServiceOrderDiagnosis => ServiceOrderDiagnosisPermission.IsAllowedProfile(profile),
            _ => false
        };
        if (!allowed)
        {
            if (operation == EmployeeProtectedOperation.ServiceOrderHistoryNote)
                throw new UnauthorizedAccessException("The employee is not permitted to perform this action.");
            throw new EmployeeCredentialChallengeException("action_not_permitted", "The employee is not permitted to perform this action.", 403);
        }

        var name = employee.PersonId is long personId
            ? await dbContext.People.AsNoTracking()
                .Where(person => person.Id == personId && person.CompanyId == companyId)
                .Select(person => (person.FirstName + " " + person.LastName).Trim())
                .SingleOrDefaultAsync(cancellationToken)
            : null;
        if (string.IsNullOrWhiteSpace(name))
        {
            if (operation == EmployeeProtectedOperation.ServiceOrderHistoryNote)
                throw new UnauthorizedAccessException("The employee cannot be identified for History attribution.");
            throw new EmployeeCredentialChallengeException("action_not_permitted", "The employee cannot be identified for attribution.", 403);
        }

        return new ValidatedEmployee(employee.Id, name, profile!);
    }

    private static void ThrowInvalidEmployeeCredentials(EmployeeProtectedOperation operation)
    {
        if (operation == EmployeeProtectedOperation.ServiceOrderHistoryNote)
            throw new UnauthorizedAccessException("Employee credentials are invalid.");
        throw new EmployeeCredentialChallengeException("invalid_employee_credentials", "Employee credentials are invalid.", 401);
    }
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
