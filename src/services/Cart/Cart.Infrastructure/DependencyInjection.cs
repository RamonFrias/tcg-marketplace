using BuildingBlocks.Application;
using BuildingBlocks.Messaging;
using Cart.Application.Abstractions;
using Cart.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Cart.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Nome do banco no AppHost (postgres.AddDatabase("cartdb")) e da connection string injetada.</summary>
    public const string ConnectionName = "cartdb";

    public static IHostApplicationBuilder AddCartInfrastructure(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddNpgsqlDbContext<CartDbContext>(
            ConnectionName,
            configureDbContextOptions: options => options.UseSnakeCaseNamingConvention());

        builder.Services.AddScoped<IUnitOfWork>(provider => provider.GetRequiredService<CartDbContext>());
        builder.Services.AddScoped<ICartRepository, CartRepository>();
        builder.Services.AddScoped<ICartListingRepository, CartListingRepository>();
        builder.Services.AddScoped<ICartShopRateRepository, CartShopRateRepository>();

        // Consumidores dos eventos do Ordering (pedido confirmado ou cancelado destrava o carrinho).
        builder.Services.AddInbox<CartDbContext>();

        // Outbox do CheckoutRequested, lido pelo Ordering (ADR 0014).
        builder.AddOutbox<CartDbContext>();

        return builder;
    }

    /// <summary>Só em Development: aplica as migrations pendentes.</summary>
    public static async Task PrepareCartDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CartDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }
}
