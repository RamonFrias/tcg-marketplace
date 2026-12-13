using BuildingBlocks.Application;
using BuildingBlocks.Messaging;
using Inventory.Application.Abstractions;
using Inventory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Inventory.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Nome do banco no AppHost (postgres.AddDatabase("inventorydb")) e da connection string injetada.</summary>
    public const string ConnectionName = "inventorydb";

    public static IHostApplicationBuilder AddInventoryInfrastructure(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        // Integração do Aspire: connection string injetada, health check, retries e telemetria do Npgsql.
        builder.AddNpgsqlDbContext<InventoryDbContext>(
            ConnectionName,
            configureDbContextOptions: options => options.UseSnakeCaseNamingConvention());

        builder.Services.AddScoped<IUnitOfWork>(provider => provider.GetRequiredService<InventoryDbContext>());
        builder.Services.AddScoped<IListingRepository, ListingRepository>();
        builder.Services.AddScoped<IReferenceRepository, ReferenceRepository>();
        builder.Services.AddScoped<IStockReservationRepository, StockReservationRepository>();
        builder.Services.AddScoped<IListingReadService, ListingReadService>();

        // Consumidores idempotentes dos eventos do Catalog e do Store (ADR 0004).
        builder.Services.AddInbox<InventoryDbContext>();

        // Outbox do ListingUpdated, lido pelo Search (ADR 0011).
        builder.AddOutbox<InventoryDbContext>();

        return builder;
    }

    /// <summary>
    /// Só em Development: aplica as migrations pendentes. Não há seed de ofertas: lojas e cards chegam por evento
    /// e as ofertas são cadastradas pela API.
    /// </summary>
    public static async Task PrepareInventoryDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }
}
