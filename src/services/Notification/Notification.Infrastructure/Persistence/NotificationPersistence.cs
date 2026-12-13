using BuildingBlocks.Application;
using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Notification.Application.UseCases;
using Notification.Domain.Notifications;
using Npgsql;

namespace Notification.Infrastructure.Persistence;

public sealed class NotificationDbContext(DbContextOptions<NotificationDbContext> options) : DbContext(options), IUnitOfWork
{
    public const string Schema = "notification";

    public DbSet<CustomerNotification> Notifications => Set<CustomerNotification>();

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyConflictException("O registro mudou entre a leitura e a gravação.", ex);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new DuplicateKeyException("O banco recusou um registro com chave única duplicada.", ex);
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<CustomerNotification>(notification =>
        {
            notification.ToTable("notifications");
            notification.HasKey(n => n.Id);
            notification.Property(n => n.Id).HasConversion(id => id.Value, value => new NotificationId(value)).ValueGeneratedNever();
            notification.Property(n => n.Email).HasMaxLength(CustomerNotification.MaxEmailLength);
            notification.Property(n => n.Kind).HasConversion<string>().HasMaxLength(20);
            notification.Property(n => n.Subject).HasMaxLength(CustomerNotification.MaxSubjectLength);
            notification.Property(n => n.Body).HasMaxLength(CustomerNotification.MaxBodyLength);

            // Um aviso por evento, mesmo se o Inbox falhar; e a listagem do cliente, do mais novo para o mais antigo.
            notification.HasIndex(n => n.SourceEventId).IsUnique();
            notification.HasIndex(n => new { n.CustomerId, n.CreatedAt });
            notification.Ignore(n => n.DomainEvents);
        });

        modelBuilder.ApplyInbox();
    }
}

internal sealed class NotificationRepository(NotificationDbContext db) : INotificationRepository
{
    public async Task<PagedResult<CustomerNotification>> ListByCustomerAsync(Guid customerId, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = db.Notifications.AsNoTracking().Where(n => n.CustomerId == customerId);
        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(n => n.CreatedAt)
            .ThenByDescending(n => n.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);
        return new PagedResult<CustomerNotification>(items, page, pageSize, total);
    }

    public void Add(CustomerNotification notification) => db.Notifications.Add(notification);
}

/// <summary>Usado só pelo `dotnet ef` para gerar migrations (ConnectionStrings__notificationdb para aplicar).</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<NotificationDbContext>
{
    public NotificationDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable($"ConnectionStrings__{DependencyInjection.ConnectionName}")
            ?? $"Host=localhost;Database={DependencyInjection.ConnectionName}";

        var options = new DbContextOptionsBuilder<NotificationDbContext>()
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention()
            .Options;

        return new NotificationDbContext(options);
    }
}
