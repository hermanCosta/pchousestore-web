using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using PcHouseStore.Api;
using PcHouseStore.Application.Security;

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

    private sealed class TestHttpContextAccessor : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }
}
