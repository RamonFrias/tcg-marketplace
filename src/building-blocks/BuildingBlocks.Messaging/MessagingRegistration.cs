using BuildingBlocks.Application;
using BuildingBlocks.Messaging.Inbox;
using BuildingBlocks.Messaging.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace BuildingBlocks.Messaging;

public static class MessagingRegistration
{
    /// <summary>Nome do Service Bus no AppHost (builder.AddAzureServiceBus("messaging")) e da conexão injetada.</summary>
    public const string ConnectionName = "messaging";

    /// <summary>Publicação pelo Outbox: <see cref="IIntegrationEventPublisher"/>, cliente do Service Bus e dispatcher.</summary>
    public static IHostApplicationBuilder AddOutbox<TContext>(this IHostApplicationBuilder builder)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(builder);

        // Integração do Aspire: conexão injetada pelo AppHost (emulador no local), health check e telemetria.
        builder.AddAzureServiceBusClient(ConnectionName);

        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<IOutboxTransport, ServiceBusOutboxTransport>();
        builder.Services.AddScoped<IIntegrationEventPublisher, EfOutboxPublisher<TContext>>();
        builder.Services.AddScoped<IOutboxDispatcher, OutboxDispatcher<TContext>>();

        return builder;
    }

    /// <summary>Consumo idempotente: <see cref="IInbox"/> no DbContext do serviço.</summary>
    public static IServiceCollection AddInbox<TContext>(this IServiceCollection services)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IInbox, EfInbox<TContext>>();

        return services;
    }
}
