using BuildingBlocks.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Search.Application.Abstractions;
using Search.Infrastructure.OpenSearch;
using Search.Infrastructure.Persistence;

namespace Search.Infrastructure;

public static partial class DependencyInjection
{
    /// <summary>Nome do banco no AppHost (postgres.AddDatabase("searchdb")) e da connection string injetada.</summary>
    public const string ConnectionName = "searchdb";

    /// <summary>
    /// Endereço do OpenSearch. O padrão usa o service discovery do Aspire (WithReference no endpoint "http" do
    /// container "opensearch"); fora do Aspire, configure Search:OpenSearchUrl.
    /// </summary>
    public const string DefaultOpenSearchUrl = "http://opensearch";

    public static IHostApplicationBuilder AddSearchInfrastructure(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddNpgsqlDbContext<SearchDbContext>(
            ConnectionName,
            configureDbContextOptions: options => options.UseSnakeCaseNamingConvention());

        builder.Services.AddScoped<IUnitOfWork>(provider => provider.GetRequiredService<SearchDbContext>());
        builder.Services.AddScoped<ISearchStore, SearchStore>();
        builder.Services.AddScoped<IReindexQueue, ReindexQueue>();

        var openSearchUrl = builder.Configuration["Search:OpenSearchUrl"] ?? DefaultOpenSearchUrl;
        builder.Services.AddHttpClient<OpenSearchCardIndex>(http => http.BaseAddress = new Uri(openSearchUrl.TrimEnd('/') + "/"));
        builder.Services.AddScoped<ICardIndex>(provider => provider.GetRequiredService<OpenSearchCardIndex>());

        builder.Services.AddHealthChecks().AddCheck<OpenSearchHealthCheck>("opensearch");

        return builder;
    }

    /// <summary>
    /// Só em Development: aplica as migrations, garante o índice da versão atual com o alias apontando para ele e, se o
    /// índice está vazio (primeira subida, versão nova do mapeamento, volume apagado ou subida anterior que caiu antes
    /// de pedir), pede a reindexação de todos os cards que o banco do Search já conhece.
    /// </summary>
    public static async Task PrepareSearchAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SearchDbContext>();
        await db.Database.MigrateAsync(cancellationToken);

        var index = scope.ServiceProvider.GetRequiredService<OpenSearchCardIndex>();
        if (await index.EnsureIndexAsync(cancellationToken))
        {
            await scope.ServiceProvider.GetRequiredService<IReindexQueue>().RequestAllAsync(cancellationToken);
            LogIndexCreated(scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Search.Infrastructure"), CardIndexDefinition.IndexName);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Índice {IndexName} vazio; todos os cards conhecidos foram pedidos para reindexação.")]
    private static partial void LogIndexCreated(ILogger logger, string indexName);
}

/// <summary>Saudável se o cluster responde verde ou amarelo.</summary>
internal sealed class OpenSearchHealthCheck(IHttpClientFactory factory, IConfiguration configuration) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            using var http = factory.CreateClient(nameof(OpenSearchCardIndex));
            http.BaseAddress ??= new Uri((configuration["Search:OpenSearchUrl"] ?? DependencyInjection.DefaultOpenSearchUrl).TrimEnd('/') + "/");
            using var response = await http.GetAsync("_cluster/health", cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return HealthCheckResult.Unhealthy($"OpenSearch respondeu {(int)response.StatusCode}.");
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            return body.Contains("\"status\":\"red\"", StringComparison.Ordinal)
                ? HealthCheckResult.Unhealthy("Cluster do OpenSearch vermelho.")
                : HealthCheckResult.Healthy();
        }
        catch (HttpRequestException ex)
        {
            return HealthCheckResult.Unhealthy("OpenSearch fora do ar.", ex);
        }
    }
}
