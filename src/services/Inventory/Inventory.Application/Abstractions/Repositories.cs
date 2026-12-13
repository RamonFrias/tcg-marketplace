using BuildingBlocks.Application;
using Inventory.Application.UseCases.Listings;
using Inventory.Domain.Listings;
using Inventory.Domain.References;
using Inventory.Domain.Reservations;

namespace Inventory.Application.Abstractions;

/// <summary>Escrita de ofertas (agregado). A leitura para a API fica em <see cref="IListingReadService"/>.</summary>
public interface IListingRepository
{
    Task<Listing?> GetByIdAsync(ListingId id, CancellationToken cancellationToken);

    /// <summary>As ofertas encontradas, por id (as que não existem ficam de fora).</summary>
    Task<IReadOnlyDictionary<Guid, Listing>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>A loja já oferta este card com a mesma condição, idioma, foil e edição?</summary>
    Task<bool> VariantExistsAsync(Listing listing, CancellationToken cancellationToken);

    void Add(Listing listing);
}

/// <summary>Reservas de estoque do checkout (uma por pedido).</summary>
public interface IStockReservationRepository
{
    Task<StockReservation?> FindAsync(Guid orderId, CancellationToken cancellationToken);

    /// <summary>Reservas ativas com o prazo vencido, das mais antigas para as mais novas.</summary>
    Task<IReadOnlyList<StockReservation>> FindExpiredAsync(DateTimeOffset now, int take, CancellationToken cancellationToken);

    void Add(StockReservation reservation);
}

/// <summary>Lojas e cards que o Inventory conhece pelos eventos do Store e do Catalog.</summary>
public interface IReferenceRepository
{
    Task<bool> ShopExistsAsync(Guid shopId, CancellationToken cancellationToken);

    Task<bool> CardExistsAsync(Guid cardId, CancellationToken cancellationToken);

    Task<KnownShop?> FindShopAsync(Guid shopId, CancellationToken cancellationToken);

    Task<KnownCard?> FindCardAsync(Guid cardId, CancellationToken cancellationToken);

    void AddShop(KnownShop shop);

    void AddCard(KnownCard card);
}

/// <summary>Consultas de ofertas, já com o nome da loja e do card (das referências locais).</summary>
public interface IListingReadService
{
    Task<ListingResponse?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    Task<PagedResult<ListingResponse>> ListAsync(ListingFilter filter, CancellationToken cancellationToken);
}

/// <summary>Filtro já validado e normalizado. Nulo = sem filtro naquele campo.</summary>
public sealed record ListingFilter(
    Guid? CardId,
    Guid? ShopId,
    CardCondition? Condition,
    string? Language,
    bool? Foil,
    bool InStockOnly,
    int Page,
    int PageSize);
