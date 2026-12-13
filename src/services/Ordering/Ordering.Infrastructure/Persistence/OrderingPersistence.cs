using BuildingBlocks.Application;
using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Npgsql;
using Ordering.Application.UseCases.Orders;
using Ordering.Domain.Orders;

namespace Ordering.Infrastructure.Persistence;

public sealed class OrderingDbContext(DbContextOptions<OrderingDbContext> options) : DbContext(options), IUnitOfWork
{
    public const string Schema = "ordering";

    public DbSet<Order> Orders => Set<Order>();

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

        modelBuilder.Entity<Order>(order =>
        {
            order.ToTable("orders");
            order.HasKey(o => o.Id);
            order.Property(o => o.Id).HasConversion(id => id.Value, value => new OrderId(value)).ValueGeneratedNever();
            order.Property(o => o.CustomerEmail).HasMaxLength(Order.MaxEmailLength);
            order.Property(o => o.PaymentMethod).HasMaxLength(10);
            order.Property(o => o.Status).HasConversion<string>().HasMaxLength(20);
            order.Property(o => o.AuthorizationCode).HasMaxLength(Order.MaxAuthorizationLength);
            order.Property(o => o.CancelReason).HasMaxLength(Order.MaxReasonLength);
            order.Property(o => o.CancelMessage).HasMaxLength(Order.MaxMessageLength);
            order.Property(o => o.Revision).IsConcurrencyToken();
            // Money fica como owned (OwnsOne) aqui, e não complex property como nos outros serviços: o EF 10 não aceita
            // complex property dentro de tipo owned (as linhas e o frete), e o mesmo tipo não pode ser os dois no modelo.
            order.OwnsOne(o => o.Total, money =>
            {
                money.Property(m => m.Amount).HasColumnName("total_amount").HasPrecision(12, 2);
                money.Property(m => m.Currency).HasColumnName("total_currency").HasMaxLength(3).IsFixedLength();
            });

            order.OwnsMany(o => o.Lines, line =>
            {
                line.ToTable("order_lines");
                line.WithOwner().HasForeignKey("order_id");
                line.HasKey("order_id", nameof(OrderLine.ListingId));
                line.Property(l => l.ListingId).ValueGeneratedNever();
                line.OwnsOne(l => l.UnitPrice, money =>
                {
                    money.Property(m => m.Amount).HasColumnName("unit_price_amount").HasPrecision(12, 2);
                    money.Property(m => m.Currency).HasColumnName("unit_price_currency").HasMaxLength(3).IsFixedLength();
                });
                line.Ignore(l => l.Subtotal);
            });
            order.Navigation(o => o.Lines).HasField("_lines").UsePropertyAccessMode(PropertyAccessMode.Field);

            order.OwnsMany(o => o.Shipping, shipping =>
            {
                shipping.ToTable("order_shipping");
                shipping.WithOwner().HasForeignKey("order_id");
                shipping.HasKey("order_id", nameof(OrderShipping.ShopId));
                shipping.Property(s => s.ShopId).ValueGeneratedNever();
                shipping.OwnsOne(s => s.Fee, money =>
                {
                    money.Property(m => m.Amount).HasColumnName("fee_amount").HasPrecision(12, 2);
                    money.Property(m => m.Currency).HasColumnName("fee_currency").HasMaxLength(3).IsFixedLength();
                });
            });
            order.Navigation(o => o.Shipping).HasField("_shipping").UsePropertyAccessMode(PropertyAccessMode.Field);

            order.HasIndex(o => new { o.CustomerId, o.PlacedAt });
            order.Ignore(o => o.SubOrders);
            order.Ignore(o => o.IsStockReserved);
            order.Ignore(o => o.DomainEvents);
        });

        modelBuilder.ApplyInbox();
        modelBuilder.ApplyOutbox();
    }
}

internal sealed class OrderRepository(OrderingDbContext db) : IOrderRepository
{
    public Task<Order?> FindAsync(Guid orderId, CancellationToken cancellationToken) =>
        db.Orders.FirstOrDefaultAsync(order => order.Id == new OrderId(orderId), cancellationToken);

    public async Task<IReadOnlyList<Order>> ListByCustomerAsync(Guid customerId, int take, CancellationToken cancellationToken) =>
        await db.Orders.AsNoTracking()
            .Where(order => order.CustomerId == customerId)
            .OrderByDescending(order => order.PlacedAt)
            .Take(take)
            .ToListAsync(cancellationToken);

    public void Add(Order order) => db.Orders.Add(order);
}

/// <summary>Usado só pelo `dotnet ef` para gerar migrations (ConnectionStrings__orderingdb para aplicar).</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<OrderingDbContext>
{
    public OrderingDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable($"ConnectionStrings__{DependencyInjection.ConnectionName}")
            ?? $"Host=localhost;Database={DependencyInjection.ConnectionName}";

        var options = new DbContextOptionsBuilder<OrderingDbContext>()
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention()
            .Options;

        return new OrderingDbContext(options);
    }
}
