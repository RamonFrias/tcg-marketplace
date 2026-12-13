using Cart.Domain.Carts;
using Cart.Domain.Listings;

namespace Cart.Application.Abstractions;

/// <summary>Carrinhos (agregado), um por cliente.</summary>
public interface ICartRepository
{
    Task<ShoppingCart?> FindAsync(Guid customerId, CancellationToken cancellationToken);

    void Add(ShoppingCart cart);
}

/// <summary>Cópia local das ofertas do Inventory, mantida pelo ListingUpdated.</summary>
public interface ICartListingRepository
{
    Task<CartListing?> FindAsync(Guid listingId, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<Guid, CartListing>> FindManyAsync(IReadOnlyCollection<Guid> listingIds, CancellationToken cancellationToken);

    void Add(CartListing listing);
}
