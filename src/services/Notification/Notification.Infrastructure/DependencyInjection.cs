using BuildingBlocks.Application;
using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Notification.Application.UseCases;
using Notification.Infrastructure.Channels;
using Notification.Infrastructure.Persistence;

namespace Notification.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Nome do banco no AppHost (postgres.AddDatabase("notificationdb")) e da connection string injetada.</summary>
    public const string ConnectionName = "notificationdb";

    public static IHostApplicationBuilder AddNotificationInfrastructure(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddNpgsqlDbContext<NotificationDbContext>(
            ConnectionName,
            configureDbContextOptions: options => options.UseSnakeCaseNamingConvention());

        builder.Services.AddScoped<IUnitOfWork>(provider => provider.GetRequiredService<NotificationDbContext>());
        builder.Services.AddScoped<INotificationRepository, NotificationRepository>();
        builder.Services.AddSingleton<INotificationChannel, LogNotificationChannel>();

        // Só consome eventos (Inbox); não publica nada, então não tem Outbox.
        builder.Services.AddInbox<NotificationDbContext>();

        return builder;
    }

    /// <summary>Só em Development: aplica as migrations pendentes.</summary>
    public static async Task PrepareNotificationDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }
}
