using BuildingBlocks.Application;
using BuildingBlocks.Messaging;
using Inventory.Domain.Listings;
using Inventory.Domain.References;
using Inventory.Domain.Reservations;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Inventory.Infrastructure.Persistence;

public sealed class InventoryDbContext(DbContextOptions<InventoryDbContext> options) : DbContext(options), IUnitOfWork
{
    public const string Schema = "inventory";

    public DbSet<Listing> Listings => Set<Listing>();

    public DbSet<KnownShop> KnownShops => Set<KnownShop>();

    public DbSet<KnownCard> KnownCards => Set<KnownCard>();

    public DbSet<StockReservation> StockReservations => Set<StockReservation>();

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
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(InventoryDbContext).Assembly);
        modelBuilder.ApplyInbox();
        modelBuilder.ApplyOutbox();
    }
}
