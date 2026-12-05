using Inventory.Application.Abstractions;
using Inventory.Domain.Listings;
using Inventory.Domain.References;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.Persistence;

internal sealed class ListingRepository(InventoryDbContext db) : IListingRepository
{
    public Task<Listing?> GetByIdAsync(ListingId id, CancellationToken cancellationToken) =>
        db.Listings.FirstOrDefaultAsync(listing => listing.Id == id, cancellationToken);

    public Task<bool> VariantExistsAsync(Listing listing, CancellationToken cancellationToken) =>
        db.Listings.AnyAsync(
            other => other.ShopId == listing.ShopId
                && other.CardId == listing.CardId
                && other.Condition == listing.Condition
                && other.Language == listing.Language
                && other.IsFoil == listing.IsFoil
                && other.Edition == listing.Edition,
            cancellationToken);

    public void Add(Listing listing) => db.Listings.Add(listing);
}

internal sealed class ReferenceRepository(InventoryDbContext db) : IReferenceRepository
{
    public Task<bool> ShopExistsAsync(Guid shopId, CancellationToken cancellationToken) =>
        db.KnownShops.AnyAsync(shop => shop.ShopId == shopId, cancellationToken);

    public Task<bool> CardExistsAsync(Guid cardId, CancellationToken cancellationToken) =>
        db.KnownCards.AnyAsync(card => card.CardId == cardId, cancellationToken);

    public Task<KnownShop?> FindShopAsync(Guid shopId, CancellationToken cancellationToken) =>
        db.KnownShops.FirstOrDefaultAsync(shop => shop.ShopId == shopId, cancellationToken);

    public Task<KnownCard?> FindCardAsync(Guid cardId, CancellationToken cancellationToken) =>
        db.KnownCards.FirstOrDefaultAsync(card => card.CardId == cardId, cancellationToken);

    public void AddShop(KnownShop shop) => db.KnownShops.Add(shop);

    public void AddCard(KnownCard card) => db.KnownCards.Add(card);
}
