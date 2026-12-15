using BuildingBlocks.Application;
using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Ordering.Application.UseCases.Orders;
using Ordering.Infrastructure.Persistence;

namespace Ordering.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Nome do banco no AppHost (postgres.AddDatabase("orderingdb")) e da connection string injetada.</summary>
    public const string ConnectionName = "orderingdb";

    public static IHostApplicationBuilder AddOrderingInfrastructure(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddNpgsqlDbContext<OrderingDbContext>(
            ConnectionName,
            configureDbContextOptions: options => options.UseSnakeCaseNamingConvention());

        builder.Services.AddScoped<IUnitOfWork>(provider => provider.GetRequiredService<OrderingDbContext>());
        builder.Services.AddScoped<IOrderRepository, OrderRepository>();

        // Consumidor idempotente do CheckoutRequested e Outbox dos pedidos de reserva e cobrança e do fim do pedido (ADR 0016).
        builder.Services.AddInbox<OrderingDbContext>();
        builder.AddOutbox<OrderingDbContext>();

        return builder;
    }

    /// <summary>Só em Development: aplica as migrations pendentes.</summary>
    public static async Task PrepareOrderingDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrderingDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }
}
