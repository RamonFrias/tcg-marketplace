using Cart.Domain.Carts;
using Cart.Domain.Listings;
using Cart.Domain.Shipping;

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

/// <summary>Cópia local do frete das lojas, mantida pelo ShippingRateChanged.</summary>
public interface ICartShopRateRepository
{
    Task<CartShopRate?> FindAsync(Guid shopId, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<Guid, CartShopRate>> FindManyAsync(IReadOnlyCollection<Guid> shopIds, CancellationToken cancellationToken);

    void Add(CartShopRate rate);
}
