using BuildingBlocks.Application;
using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Shipping.Application.UseCases;
using Shipping.Infrastructure.Persistence;

namespace Shipping.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Nome do banco no AppHost (postgres.AddDatabase("shippingdb")) e da connection string injetada.</summary>
    public const string ConnectionName = "shippingdb";

    public static IHostApplicationBuilder AddShippingInfrastructure(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddNpgsqlDbContext<ShippingDbContext>(
            ConnectionName,
            configureDbContextOptions: options => options.UseSnakeCaseNamingConvention());

        builder.Services.AddScoped<IUnitOfWork>(provider => provider.GetRequiredService<ShippingDbContext>());
        builder.Services.AddScoped<IShopShippingRepository, ShopShippingRepository>();
        builder.Services.AddScoped<IShipmentRepository, ShipmentRepository>();

        // Consumidores idempotentes do ShopRegistered e do OrderConfirmed; Outbox do frete e do despacho (ADR 0017).
        builder.Services.AddInbox<ShippingDbContext>();
        builder.AddOutbox<ShippingDbContext>();

        return builder;
    }

    /// <summary>Só em Development: aplica as migrations pendentes.</summary>
    public static async Task PrepareShippingDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ShippingDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }
}
