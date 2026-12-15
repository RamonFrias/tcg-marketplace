using BuildingBlocks.Application;
using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Npgsql;
using Shipping.Application.UseCases;
using Shipping.Domain.Shipping;

namespace Shipping.Infrastructure.Persistence;

public sealed class ShippingDbContext(DbContextOptions<ShippingDbContext> options) : DbContext(options), IUnitOfWork
{
    public const string Schema = "shipping";

    public DbSet<ShopShipping> Shops => Set<ShopShipping>();

    public DbSet<Shipment> Shipments => Set<Shipment>();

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

        modelBuilder.Entity<ShopShipping>(shop =>
        {
            shop.ToTable("shops");
            shop.HasKey(s => s.Id);
            shop.Property(s => s.Id).HasColumnName("shop_id").ValueGeneratedNever();
            shop.Property(s => s.Revision).IsConcurrencyToken();
            shop.ComplexProperty(s => s.Fee, money =>
            {
                money.Property(m => m.Amount).HasColumnName("fee_amount").HasPrecision(12, 2);
                money.Property(m => m.Currency).HasColumnName("fee_currency").HasMaxLength(3).IsFixedLength();
            });
            shop.Ignore(s => s.ShopId);
            shop.Ignore(s => s.DomainEvents);
        });

        modelBuilder.Entity<Shipment>(shipment =>
        {
            shipment.ToTable("shipments");
            shipment.HasKey(s => s.Id);
            shipment.Property(s => s.Id).HasConversion(id => id.Value, value => new ShipmentId(value)).ValueGeneratedNever();
            shipment.Property(s => s.CustomerEmail).HasMaxLength(Shipment.MaxEmailLength);
            shipment.Property(s => s.TrackingCode).HasMaxLength(Shipment.MaxTrackingLength);
            shipment.Property(s => s.Status).HasConversion<string>().HasMaxLength(20);
            shipment.Property(s => s.Revision).IsConcurrencyToken();
            shipment.ComplexProperty(s => s.Fee, money =>
            {
                money.Property(m => m.Amount).HasColumnName("fee_amount").HasPrecision(12, 2);
                money.Property(m => m.Currency).HasColumnName("fee_currency").HasMaxLength(3).IsFixedLength();
            });

            // Um envio por loja e pedido: a segunda entrega simultânea do OrderConfirmed esbarra aqui.
            shipment.HasIndex(s => new { s.OrderId, s.ShopId }).IsUnique();
            shipment.HasIndex(s => new { s.ShopId, s.Status, s.CreatedAt });
            shipment.Ignore(s => s.DomainEvents);
        });

        modelBuilder.ApplyInbox();
        modelBuilder.ApplyOutbox();
    }
}

internal sealed class ShopShippingRepository(ShippingDbContext db) : IShopShippingRepository
{
    public Task<ShopShipping?> FindAsync(Guid shopId, CancellationToken cancellationToken) =>
        db.Shops.FirstOrDefaultAsync(shop => shop.Id == shopId, cancellationToken);

    public void Add(ShopShipping shop) => db.Shops.Add(shop);
}

internal sealed class ShipmentRepository(ShippingDbContext db) : IShipmentRepository
{
    public Task<Shipment?> FindAsync(Guid shipmentId, CancellationToken cancellationToken) =>
        db.Shipments.FirstOrDefaultAsync(shipment => shipment.Id == new ShipmentId(shipmentId), cancellationToken);

    public async Task<IReadOnlyList<Shipment>> ListByOrderAsync(Guid orderId, CancellationToken cancellationToken) =>
        await db.Shipments.Where(shipment => shipment.OrderId == orderId).OrderBy(shipment => shipment.CreatedAt).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Shipment>> ListByShopAsync(Guid shopId, ShipmentStatus? status, int take, CancellationToken cancellationToken) =>
        await db.Shipments.AsNoTracking()
            .Where(shipment => shipment.ShopId == shopId && (status == null || shipment.Status == status))
            .OrderBy(shipment => shipment.CreatedAt)
            .Take(take)
            .ToListAsync(cancellationToken);

    public void Add(Shipment shipment) => db.Shipments.Add(shipment);
}

/// <summary>Usado só pelo `dotnet ef` para gerar migrations (ConnectionStrings__shippingdb para aplicar).</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<ShippingDbContext>
{
    public ShippingDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable($"ConnectionStrings__{DependencyInjection.ConnectionName}")
            ?? $"Host=localhost;Database={DependencyInjection.ConnectionName}";

        var options = new DbContextOptionsBuilder<ShippingDbContext>()
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention()
            .Options;

        return new ShippingDbContext(options);
    }
}
