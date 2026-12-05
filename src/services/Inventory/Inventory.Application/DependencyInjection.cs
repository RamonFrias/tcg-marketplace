using BuildingBlocks.Application;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Inventory.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddInventoryApplication(this IServiceCollection services)
    {
        var assembly = typeof(DependencyInjection).Assembly;

        services.AddHandlersFromAssembly(assembly);
        services.AddValidatorsFromAssembly(assembly, ServiceLifetime.Singleton);
        services.TryAddSingleton(TimeProvider.System);

        return services;
    }
}
