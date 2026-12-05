using BuildingBlocks.Application;
using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Store.Application.Abstractions;
using Store.Infrastructure.Persistence;
using Store.Infrastructure.Seed;

namespace Store.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Nome do banco no AppHost (postgres.AddDatabase("storedb")) e da connection string injetada.</summary>
    public const string ConnectionName = "storedb";

    public static IHostApplicationBuilder AddStoreInfrastructure(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        // Integração do Aspire: connection string injetada, health check, retries e telemetria do Npgsql.
        builder.AddNpgsqlDbContext<StoreDbContext>(
            ConnectionName,
            configureDbContextOptions: options => options.UseSnakeCaseNamingConvention());

        builder.Services.AddScoped<IUnitOfWork>(provider => provider.GetRequiredService<StoreDbContext>());

        // Outbox no banco do serviço + dispatcher que publica no Service Bus (ADR 0004).
        builder.AddOutbox<StoreDbContext>();
        builder.Services.AddScoped<IShopRepository, ShopRepository>();
        builder.Services.AddScoped<IShopReadService, ShopReadService>();

        return builder;
    }

    /// <summary>Só em Development: aplica as migrations pendentes e popula o seed se não houver lojas.</summary>
    public static async Task PrepareStoreDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<StoreDbContext>();
        var publisher = scope.ServiceProvider.GetRequiredService<IIntegrationEventPublisher>();
        var clock = scope.ServiceProvider.GetService<TimeProvider>() ?? TimeProvider.System;

        await db.Database.MigrateAsync(cancellationToken);
        await StoreSeed.SeedAsync(db, publisher, clock, cancellationToken);
    }
}
