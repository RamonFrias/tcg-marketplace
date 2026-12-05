using BuildingBlocks.Application;
using BuildingBlocks.Messaging;
using Catalog.Application.Abstractions;
using Catalog.Infrastructure.Import;
using Catalog.Infrastructure.Persistence;
using Catalog.Infrastructure.Seed;
using System.Net.Http.Headers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Catalog.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Nome do banco no AppHost (postgres.AddDatabase("catalogdb")) e da connection string injetada.</summary>
    public const string ConnectionName = "catalogdb";

    public static IHostApplicationBuilder AddCatalogInfrastructure(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        // Integração do Aspire: connection string injetada, health check, retries e telemetria do Npgsql.
        builder.AddNpgsqlDbContext<CatalogDbContext>(
            ConnectionName,
            configureDbContextOptions: options => options.UseSnakeCaseNamingConvention());

        builder.Services.AddScoped<IUnitOfWork>(provider => provider.GetRequiredService<CatalogDbContext>());

        // Outbox no banco do serviço + dispatcher que publica no Service Bus (ADR 0004).
        builder.AddOutbox<CatalogDbContext>();
        builder.Services.AddScoped<ICardRepository, CardRepository>();
        builder.Services.AddScoped<ICardReadService, CardReadService>();
        builder.Services.AddScoped<ICardImportRepository, CardImportRepository>();

        AddCardSources(builder);

        return builder;
    }

    /// <summary>Fontes da importação (ADR 0012). Clientes tipados: a resiliência padrão do ServiceDefaults vale para os dois.</summary>
    private static void AddCardSources(IHostApplicationBuilder builder)
    {
        builder.Services.AddHttpClient<ScryfallCardSource>(http =>
        {
            http.BaseAddress = ScryfallCardSource.BaseAddress;
            http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("tcg-marketplace", "0.1"));
            http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        });
        builder.Services.AddHttpClient<PokemonTcgCardSource>(http =>
        {
            http.BaseAddress = PokemonTcgCardSource.BaseAddress;
            var apiKey = builder.Configuration["Catalog:PokemonTcgApiKey"];
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                http.DefaultRequestHeaders.Add("X-Api-Key", apiKey);
            }
        });
        builder.Services.AddTransient<ICardSource>(provider => provider.GetRequiredService<ScryfallCardSource>());
        builder.Services.AddTransient<ICardSource>(provider => provider.GetRequiredService<PokemonTcgCardSource>());
    }

    /// <summary>Só em Development: aplica as migrations pendentes e popula o seed se o catálogo estiver vazio.</summary>
    public static async Task PrepareCatalogDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var publisher = scope.ServiceProvider.GetRequiredService<IIntegrationEventPublisher>();
        var clock = scope.ServiceProvider.GetService<TimeProvider>() ?? TimeProvider.System;

        await db.Database.MigrateAsync(cancellationToken);
        await CatalogSeed.SeedAsync(db, publisher, clock, cancellationToken);
    }
}
