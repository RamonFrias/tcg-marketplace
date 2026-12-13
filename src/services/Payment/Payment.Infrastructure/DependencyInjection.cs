using BuildingBlocks.Application;
using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Payment.Application.UseCases.Payments;
using Payment.Infrastructure.Persistence;

namespace Payment.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Nome do banco no AppHost (postgres.AddDatabase("paymentdb")) e da connection string injetada.</summary>
    public const string ConnectionName = "paymentdb";

    public static IHostApplicationBuilder AddPaymentInfrastructure(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddNpgsqlDbContext<PaymentDbContext>(
            ConnectionName,
            configureDbContextOptions: options => options.UseSnakeCaseNamingConvention());

        builder.Services.AddScoped<IUnitOfWork>(provider => provider.GetRequiredService<PaymentDbContext>());
        builder.Services.AddScoped<IPaymentRepository, PaymentRepository>();

        // Consumidor idempotente do PaymentRequested e Outbox do PaymentApproved / PaymentFailed (ADR 0015).
        builder.Services.AddInbox<PaymentDbContext>();
        builder.AddOutbox<PaymentDbContext>();

        return builder;
    }

    /// <summary>Só em Development: aplica as migrations pendentes.</summary>
    public static async Task PreparePaymentDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }
}
