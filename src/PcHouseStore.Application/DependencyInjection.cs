using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PcHouseStore.Application.ServiceOrders.History;

namespace PcHouseStore.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.TryAddSingleton<TimeProvider>(TimeProvider.System);
        services.TryAddSingleton<IServiceOrderHistoryQueryValidator, ServiceOrderHistoryQueryValidator>();
        services.TryAddSingleton<IServiceOrderHistoryAppendValidator, ServiceOrderHistoryAppendValidator>();
        services.TryAddScoped<IServiceOrderHistoryQueryHandler, ServiceOrderHistoryQueryHandler>();
        services.TryAddScoped<IServiceOrderHistoryCommandHandler, ServiceOrderHistoryCommandHandler>();
        return services;
    }
}
