using System.Security.Claims;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PcHouseStore.Application.Security;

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

public static class ServiceOrderHistoryAdapterRegistration
{
    public static IServiceCollection AddServiceOrderHistoryAdapters(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.TryAddScoped<IShopSessionContext, AuthenticatedShopSessionContext>();
        return services;
    }
}
