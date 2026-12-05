using BuildingBlocks.Application;
using Inventory.Application.UseCases.Listings;
using Inventory.Domain.Listings;
using Inventory.Domain.References;

namespace Inventory.Application.Abstractions;

/// <summary>Escrita de ofertas (agregado). A leitura para a API fica em <see cref="IListingReadService"/>.</summary>
public interface IListingRepository
{
    Task<Listing?> GetByIdAsync(ListingId id, CancellationToken cancellationToken);

    /// <summary>A loja já oferta este card com a mesma condição, idioma, foil e edição?</summary>
    Task<bool> VariantExistsAsync(Listing listing, CancellationToken cancellationToken);

    void Add(Listing listing);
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
