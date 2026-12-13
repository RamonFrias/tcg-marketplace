using BuildingBlocks.Application;
using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Npgsql;
using Payment.Application.UseCases.Payments;
using Payment.Domain.Payments;

namespace Payment.Infrastructure.Persistence;

public sealed class PaymentDbContext(DbContextOptions<PaymentDbContext> options) : DbContext(options), IUnitOfWork
{
    public const string Schema = "payment";

    public DbSet<OrderPayment> Payments => Set<OrderPayment>();

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new DuplicateKeyException("O banco recusou um registro com chave única duplicada.", ex);
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<OrderPayment>(payment =>
        {
            payment.ToTable("payments");
            payment.HasKey(p => p.Id);
            payment.Property(p => p.Id).HasConversion(id => id.Value, value => new PaymentId(value)).ValueGeneratedNever();
            payment.Property(p => p.Method).HasConversion<string>().HasMaxLength(10);
            payment.Property(p => p.Status).HasConversion<string>().HasMaxLength(10);
            payment.Property(p => p.AuthorizationCode).HasMaxLength(OrderPayment.MaxAuthorizationLength);
            payment.Property(p => p.DeclineReason).HasMaxLength(OrderPayment.MaxReasonLength);
            payment.Property(p => p.DeclineMessage).HasMaxLength(OrderPayment.MaxMessageLength);
            payment.ComplexProperty(p => p.Amount, amount =>
            {
                amount.Property(money => money.Amount).HasColumnName("amount").HasPrecision(12, 2);
                amount.Property(money => money.Currency).HasColumnName("currency").HasMaxLength(3).IsFixedLength();
            });

            // No máximo uma cobrança por pedido: a segunda entrega simultânea esbarra aqui (ADR 0015).
            payment.HasIndex(p => p.OrderId).IsUnique();
            payment.HasIndex(p => p.CustomerId);
            payment.Ignore(p => p.DomainEvents);
        });

        modelBuilder.ApplyInbox();
        modelBuilder.ApplyOutbox();
    }
}

internal sealed class PaymentRepository(PaymentDbContext db) : IPaymentRepository
{
    public Task<OrderPayment?> FindByOrderAsync(Guid orderId, CancellationToken cancellationToken) =>
        db.Payments.FirstOrDefaultAsync(payment => payment.OrderId == orderId, cancellationToken);

    public void Add(OrderPayment payment) => db.Payments.Add(payment);
}

/// <summary>Usado só pelo `dotnet ef` para gerar migrations (ConnectionStrings__paymentdb para aplicar).</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<PaymentDbContext>
{
    public PaymentDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable($"ConnectionStrings__{DependencyInjection.ConnectionName}")
            ?? $"Host=localhost;Database={DependencyInjection.ConnectionName}";

        var options = new DbContextOptionsBuilder<PaymentDbContext>()
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention()
            .Options;

        return new PaymentDbContext(options);
    }
}
