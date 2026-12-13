using BuildingBlocks.Application;
using BuildingBlocks.Messaging;
using Cart.Application.Abstractions;
using Cart.Domain.Carts;
using Cart.Domain.Listings;
using Cart.Domain.Shipping;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Npgsql;

namespace Cart.Infrastructure.Persistence;

public sealed class CartDbContext(DbContextOptions<CartDbContext> options) : DbContext(options), IUnitOfWork
{
    public const string Schema = "cart";

    public DbSet<ShoppingCart> Carts => Set<ShoppingCart>();

    public DbSet<CartListing> Listings => Set<CartListing>();

    public DbSet<CartShopRate> ShopRates => Set<CartShopRate>();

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

        modelBuilder.Entity<ShoppingCart>(cart =>
        {
            cart.ToTable("carts");
            cart.HasKey(c => c.Id);
            cart.Property(c => c.Id).HasConversion(id => id.Value, value => new CartId(value)).ValueGeneratedNever();
            cart.Property(c => c.Revision).IsConcurrencyToken();
            cart.Property(c => c.PendingCheckoutKey).HasMaxLength(ShoppingCart.MaxIdempotencyKeyLength);
            cart.Property(c => c.PendingCheckoutTotal).HasPrecision(12, 2);
            cart.Ignore(c => c.DomainEvents);

            // Itens fazem parte do agregado: tabela própria, sempre carregada e gravada junto com o carrinho.
            cart.OwnsMany(c => c.Items, item =>
            {
                item.ToTable("cart_items");
                item.WithOwner().HasForeignKey("cart_id");
                item.HasKey("cart_id", nameof(CartItem.ListingId));
                item.Property(i => i.ListingId).ValueGeneratedNever();
            });
            cart.Navigation(c => c.Items).HasField("_items").UsePropertyAccessMode(PropertyAccessMode.Field);
        });

        modelBuilder.Entity<CartListing>(listing =>
        {
            listing.ToTable("listings");
            listing.HasKey(l => l.ListingId);
            listing.Property(l => l.ListingId).ValueGeneratedNever();
            listing.Property(l => l.Condition).HasMaxLength(CartListing.MaxConditionLength);
            listing.Property(l => l.Language).HasMaxLength(CartListing.MaxLanguageLength);
            listing.Property(l => l.Edition).HasMaxLength(CartListing.MaxEditionLength);
            listing.ComplexProperty(l => l.Price, price =>
            {
                price.Property(money => money.Amount).HasColumnName("price_amount").HasPrecision(12, 2);
                price.Property(money => money.Currency).HasColumnName("price_currency").HasMaxLength(3).IsFixedLength();
            });

            // Duas entregas de revisões diferentes ao mesmo tempo: a segunda esbarra aqui e volta para a fila.
            listing.Property(l => l.Revision).IsConcurrencyToken();
        });

        // Cópia do frete das lojas (ADR 0017), com a mesma proteção por revisão.
        modelBuilder.Entity<CartShopRate>(rate =>
        {
            rate.ToTable("shop_rates");
            rate.HasKey(r => r.ShopId);
            rate.Property(r => r.ShopId).ValueGeneratedNever();
            rate.ComplexProperty(r => r.Fee, fee =>
            {
                fee.Property(money => money.Amount).HasColumnName("fee_amount").HasPrecision(12, 2);
                fee.Property(money => money.Currency).HasColumnName("fee_currency").HasMaxLength(3).IsFixedLength();
            });
            rate.Property(r => r.Revision).IsConcurrencyToken();
        });

        modelBuilder.ApplyInbox();
        modelBuilder.ApplyOutbox();
    }
}

internal sealed class CartRepository(CartDbContext db) : ICartRepository
{
    public Task<ShoppingCart?> FindAsync(Guid customerId, CancellationToken cancellationToken) =>
        db.Carts.FirstOrDefaultAsync(cart => cart.Id == new CartId(customerId), cancellationToken);

    public void Add(ShoppingCart cart) => db.Carts.Add(cart);
}

internal sealed class CartShopRateRepository(CartDbContext db) : ICartShopRateRepository
{
    public Task<CartShopRate?> FindAsync(Guid shopId, CancellationToken cancellationToken) =>
        db.ShopRates.FirstOrDefaultAsync(rate => rate.ShopId == shopId, cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, CartShopRate>> FindManyAsync(IReadOnlyCollection<Guid> shopIds, CancellationToken cancellationToken)
    {
        if (shopIds.Count == 0)
        {
            return new Dictionary<Guid, CartShopRate>();
        }

        return await db.ShopRates.AsNoTracking()
            .Where(rate => shopIds.Contains(rate.ShopId))
            .ToDictionaryAsync(rate => rate.ShopId, cancellationToken);
    }

    public void Add(CartShopRate rate) => db.ShopRates.Add(rate);
}

internal sealed class CartListingRepository(CartDbContext db) : ICartListingRepository
{
    public Task<CartListing?> FindAsync(Guid listingId, CancellationToken cancellationToken) =>
        db.Listings.FirstOrDefaultAsync(listing => listing.ListingId == listingId, cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, CartListing>> FindManyAsync(
        IReadOnlyCollection<Guid> listingIds,
        CancellationToken cancellationToken)
    {
        if (listingIds.Count == 0)
        {
            return new Dictionary<Guid, CartListing>();
        }

        return await db.Listings
            .Where(listing => listingIds.Contains(listing.ListingId))
            .ToDictionaryAsync(listing => listing.ListingId, cancellationToken);
    }

    public void Add(CartListing listing) => db.Listings.Add(listing);
}

/// <summary>
/// Usado só pelo `dotnet ef` para gerar migrations. Gerar não conecta no banco; aplicar usa a connection string
/// da variável ConnectionStrings__cartdb (a mesma que o Aspire injeta).
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<CartDbContext>
{
    public CartDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable($"ConnectionStrings__{DependencyInjection.ConnectionName}")
            ?? $"Host=localhost;Database={DependencyInjection.ConnectionName}";

        var options = new DbContextOptionsBuilder<CartDbContext>()
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention()
            .Options;

        return new CartDbContext(options);
    }
}
