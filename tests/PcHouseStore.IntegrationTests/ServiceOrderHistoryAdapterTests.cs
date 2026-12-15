using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using PcHouseStore.Api;
using PcHouseStore.Application.Security;
using PcHouseStore.Application.ServiceOrders.Creation;
using PcHouseStore.Infrastructure.Persistence;
using PcHouseStore.Infrastructure.Persistence.Entities;

namespace PcHouseStore.IntegrationTests;

public sealed class ServiceOrderHistoryAdapterTests
{
    [Fact]
    public void AdapterRegistrationProvidesScopedShopSessionContext()
    {
        var services = new ServiceCollection();
        services.AddServiceOrderHistoryAdapters();

        var descriptor = Assert.Single(services, service => service.ServiceType == typeof(IShopSessionContext));
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
        Assert.Equal(typeof(AuthenticatedShopSessionContext), descriptor.ImplementationType);
        var employeeValidator = Assert.Single(services, service => service.ServiceType == typeof(IEmployeeCredentialChallengeValidator));
        Assert.Equal(ServiceLifetime.Scoped, employeeValidator.Lifetime);
        Assert.Equal(typeof(EmployeeManagementHistoryNoteValidator), employeeValidator.ImplementationType);
    }

    [Fact]
    public void ShopContextReadsOnlyAuthenticatedShopSessionClaims()
    {
        var accessor = new TestHttpContextAccessor
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim("company_id", "41"),
                    new Claim("shop_id", "7"),
                    new Claim("shop_session_id", "99")
                ], "ShopBearer"))
            }
        };
        var context = new AuthenticatedShopSessionContext(accessor);

        Assert.Equal(41, context.CompanyId);
        Assert.Equal(7, context.ShopId);
    }

    [Fact]
    public void ShopContextRejectsUnauthenticatedOrIncompleteClaims()
    {
        var unauthenticated = new TestHttpContextAccessor();
        var missingScope = new TestHttpContextAccessor
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim("company_id", "41"), new Claim("shop_session_id", "99")], "ShopBearer"))
            }
        };

        Assert.Throws<UnauthorizedAccessException>(() => new AuthenticatedShopSessionContext(unauthenticated).CompanyId);
        Assert.Throws<UnauthorizedAccessException>(() => new AuthenticatedShopSessionContext(missingScope).ShopId);
    }

    [PostgreSqlFact]
    public async Task EmployeeAdapterUsesEmployeeManagementCredentialValidationAndCurrentCompanyScope()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable("PC_HOUSESTORE_TEST_CONNECTION_STRING");
        Assert.False(string.IsNullOrWhiteSpace(baseConnectionString));
        var schema = $"pc_house_store_history_employee_{Guid.NewGuid():N}";

        await using (var adminConnection = new NpgsqlConnection(baseConnectionString))
        {
            await adminConnection.OpenAsync();
            await using var createSchema = adminConnection.CreateCommand();
            createSchema.CommandText = $"CREATE SCHEMA \"{schema}\"";
            await createSchema.ExecuteNonQueryAsync();
        }

        try
        {
            var scopedConnection = new NpgsqlConnectionStringBuilder(baseConnectionString) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<PcHouseStoreDbContext>().UseNpgsql(scopedConnection).Options;
            await using var dbContext = new PcHouseStoreDbContext(options);
            await dbContext.Database.MigrateAsync();

            var firstCompany = new CompanyRecord { Name = "History Company One", Address = "A", ContactOne = "A", IsActive = true };
            var secondCompany = new CompanyRecord { Name = "History Company Two", Address = "B", ContactOne = "B", IsActive = true };
            dbContext.Companies.AddRange(firstCompany, secondCompany);
            await dbContext.SaveChangesAsync();

            var firstShop = new ShopRecord { CompanyId = firstCompany.Id, Code = "HISTORY-EMP-1", Name = "First", IsActive = true };
            var secondShop = new ShopRecord { CompanyId = secondCompany.Id, Code = "HISTORY-EMP-2", Name = "Second", IsActive = true };
            dbContext.Shops.AddRange(firstShop, secondShop);
            await dbContext.SaveChangesAsync();

            var managerPerson = new PersonRecord { CompanyId = firstCompany.Id, FirstName = "Mara", LastName = "Manager", ContactNo = "1" };
            var employeePerson = new PersonRecord { CompanyId = firstCompany.Id, FirstName = "Terry", LastName = "Technician", ContactNo = "2" };
            dbContext.People.AddRange(managerPerson, employeePerson);
            await dbContext.SaveChangesAsync();

            var hasher = new PasswordHasher<EmployeeRecord>();
            var manager = CreateEmployee(firstCompany.Id, managerPerson.Id, "MANAGER-1", hasher);
            var employee = CreateEmployee(firstCompany.Id, employeePerson.Id, "EMPLOYEE-1", hasher);
            dbContext.Employees.AddRange(manager, employee);
            await dbContext.SaveChangesAsync();

            dbContext.EmployeeRoleAssignments.AddRange(
                CreateRole(firstCompany.Id, manager.Id, "MANAGER"),
                CreateRole(firstCompany.Id, employee.Id, "EMPLOYEE"));
            var firstSession = CreateSession(firstCompany.Id, firstShop.Id);
            var secondSession = CreateSession(secondCompany.Id, secondShop.Id);
            dbContext.ShopSessions.AddRange(firstSession, secondSession);
            await dbContext.SaveChangesAsync();

            var accessor = new TestHttpContextAccessor();
            SetPrincipal(accessor, firstCompany.Id, firstShop.Id, firstSession.Id);
            var shopContext = new AuthenticatedShopSessionContext(accessor);
            var validator = new EmployeeManagementHistoryNoteValidator(accessor, dbContext, hasher, shopContext);

            var managerResult = await validator.ValidateAsync(
                new EmployeeCredentialChallenge("MANAGER-1", "correct-password"),
                firstCompany.Id,
                EmployeeProtectedOperation.ServiceOrderHistoryNote);
            var employeeResult = await validator.ValidateAsync(
                new EmployeeCredentialChallenge("EMPLOYEE-1", "correct-password"),
                firstCompany.Id,
                EmployeeProtectedOperation.ServiceOrderHistoryNote);

            Assert.Equal(manager.Id, managerResult.EmployeeId);
            Assert.Equal("Mara Manager", managerResult.EmployeeNameSnapshot);
            Assert.Equal("MANAGER", managerResult.Profile);
            Assert.Equal(employee.Id, employeeResult.EmployeeId);
            Assert.Equal("Terry Technician", employeeResult.EmployeeNameSnapshot);
            Assert.Equal("EMPLOYEE", employeeResult.Profile);

            var invalidCredentials = await Assert.ThrowsAsync<EmployeeCredentialChallengeException>(() => validator.ValidateAsync(
                new EmployeeCredentialChallenge("EMPLOYEE-1", "wrong-password"),
                firstCompany.Id,
                EmployeeProtectedOperation.ServiceOrderHistoryNote));
            Assert.Equal(401, invalidCredentials.StatusCode);
            Assert.Equal("invalid_employee_credentials", invalidCredentials.Code);

            SetPrincipal(accessor, secondCompany.Id, secondShop.Id, secondSession.Id);
            var foreignCompany = await Assert.ThrowsAsync<EmployeeCredentialChallengeException>(() => validator.ValidateAsync(
                new EmployeeCredentialChallenge("EMPLOYEE-1", "correct-password"),
                secondCompany.Id,
                EmployeeProtectedOperation.ServiceOrderHistoryNote));
            Assert.Equal(401, foreignCompany.StatusCode);
        }
        finally
        {
            await using var cleanupConnection = new NpgsqlConnection(baseConnectionString);
            await cleanupConnection.OpenAsync();
            await using var dropSchema = cleanupConnection.CreateCommand();
            dropSchema.CommandText = $"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE";
            await dropSchema.ExecuteNonQueryAsync();
        }
    }

    private static EmployeeRecord CreateEmployee(long companyId, long personId, string code, IPasswordHasher<EmployeeRecord> hasher)
    {
        var employee = new EmployeeRecord
        {
            CompanyId = companyId,
            PersonId = personId,
            EmployeeCode = code,
            IsActive = true,
            MustChangePasswordAtNextUse = false,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        employee.PasswordHash = hasher.HashPassword(employee, "correct-password");
        return employee;
    }

    private static EmployeeRoleAssignmentRecord CreateRole(long companyId, long employeeId, string profile) => new()
    {
        CompanyId = companyId,
        EmployeeId = employeeId,
        RoleCode = profile,
        IsActive = true,
        AssignedAt = DateTime.UtcNow
    };

    private static ShopSessionRecord CreateSession(long companyId, long shopId) => new()
    {
        CompanyId = companyId,
        ShopId = shopId,
        IssuedAt = DateTime.UtcNow,
        RowVersion = 1
    };

    private static void SetPrincipal(TestHttpContextAccessor accessor, long companyId, long shopId, long sessionId) =>
        accessor.HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim("company_id", companyId.ToString()),
                new Claim("shop_id", shopId.ToString()),
                new Claim("shop_session_id", sessionId.ToString())
            ], "ShopBearer"))
        };

    private sealed class TestHttpContextAccessor : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }
}
