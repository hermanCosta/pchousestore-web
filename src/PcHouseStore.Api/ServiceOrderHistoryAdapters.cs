using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PcHouseStore.Application.Security;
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
        if (operation != EmployeeProtectedOperation.ServiceOrderHistoryNote)
            throw new ArgumentOutOfRangeException(nameof(operation));

        var context = httpContextAccessor.HttpContext;
        if (context?.User.Identity?.IsAuthenticated != true ||
            companyId <= 0 || shopSessionContext.CompanyId != companyId || shopSessionContext.ShopId <= 0)
            throw new UnauthorizedAccessException("A valid authenticated ShopSession is required.");

        var authentication = await EmployeeAdministrationEndpoints.AuthenticateEmployeeAsync(
            new EmployeeChallengeRequest(challenge.EmployeeCode, challenge.Password),
            context.User,
            dbContext,
            passwordHasher,
            context,
            cancellationToken,
            managerOnly: false,
            allowMandatoryPasswordChange: false);

        if (authentication.Error is not null || authentication.Employee is not { } employee)
            throw new UnauthorizedAccessException("Employee credentials are invalid or the account is not eligible for protected operations.");

        var profile = await dbContext.EmployeeRoleAssignments.AsNoTracking()
            .Where(assignment => assignment.CompanyId == companyId &&
                                 assignment.EmployeeId == employee.Id &&
                                 assignment.IsActive)
            .Select(assignment => assignment.RoleCode)
            .SingleOrDefaultAsync(cancellationToken);
        if (!ServiceOrderHistoryNotePermission.IsAllowedProfile(profile))
            throw new UnauthorizedAccessException("The employee profile is not permitted to add a ServiceOrder History note.");

        var name = employee.PersonId is long personId
            ? await dbContext.People.AsNoTracking()
                .Where(person => person.Id == personId && person.CompanyId == companyId)
                .Select(person => (person.FirstName + " " + person.LastName).Trim())
                .SingleOrDefaultAsync(cancellationToken)
            : null;
        if (string.IsNullOrWhiteSpace(name))
            throw new UnauthorizedAccessException("The employee cannot be identified for History attribution.");

        return new ValidatedEmployee(employee.Id, name, profile!);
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
