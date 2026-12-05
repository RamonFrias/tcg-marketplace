using BuildingBlocks.Application;
using Inventory.Application.Abstractions;
using Inventory.Application.UseCases.Listings;
using Inventory.Domain.Listings;
using Inventory.Domain.References;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.Persistence;

/// <summary>Junta a oferta com as referências locais de loja e card: a resposta já sai com os nomes, sem chamar outro serviço.</summary>
internal sealed class ListingReadService(InventoryDbContext db) : IListingReadService
{
    public async Task<ListingResponse?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        var listingId = new ListingId(id);
        var row = await Join(db.Listings.AsNoTracking().Where(listing => listing.Id == listingId))
            .FirstOrDefaultAsync(cancellationToken);
        return row is null ? null : ToResponse(row);
    }

    public async Task<PagedResult<ListingResponse>> ListAsync(ListingFilter filter, CancellationToken cancellationToken)
    {
        var listings = db.Listings.AsNoTracking();

        if (filter.CardId is { } cardId)
        {
            listings = listings.Where(listing => listing.CardId == cardId);
        }

        if (filter.ShopId is { } shopId)
        {
            listings = listings.Where(listing => listing.ShopId == shopId);
        }

        if (filter.Condition is { } condition)
        {
            listings = listings.Where(listing => listing.Condition == condition);
        }

        if (filter.Language is { } language)
        {
            listings = listings.Where(listing => listing.Language == language);
        }

        if (filter.Foil is { } foil)
        {
            listings = listings.Where(listing => listing.IsFoil == foil);
        }

        if (filter.InStockOnly)
        {
            listings = listings.Where(listing => listing.Quantity > 0);
        }

        var rows = Join(listings);
        var total = await rows.CountAsync(cancellationToken);
        var page = await rows
            .OrderBy(row => row.Listing.Price.Amount)
            .ThenBy(row => row.Listing.Id)
            .Skip((filter.Page - 1) * filter.PageSize)
            .Take(filter.PageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<ListingResponse>([.. page.Select(ToResponse)], filter.Page, filter.PageSize, total);
    }

    // Só existem ofertas de lojas e cards conhecidos (o handler confere), então o join interno não perde linhas.
    // Projeção com inicializador (não construtor) para o EF conseguir traduzir o OrderBy feito depois.
    private IQueryable<ListingRow> Join(IQueryable<Listing> listings) =>
        from listing in listings
        join shop in db.KnownShops on listing.ShopId equals shop.ShopId
        join card in db.KnownCards on listing.CardId equals card.CardId
        select new ListingRow { Listing = listing, Shop = shop, Card = card };

    private static ListingResponse ToResponse(ListingRow row) => new(
        row.Listing.Id.Value,
        row.Listing.ShopId,
        row.Shop.Name,
        row.Shop.Slug,
        row.Listing.CardId,
        row.Card.Name,
        row.Card.Game,
        row.Card.SetCode,
        row.Card.CollectorNumber,
        row.Listing.Condition.Code(),
        row.Listing.Language,
        row.Listing.IsFoil,
        row.Listing.Edition,
        row.Listing.Price.Amount,
        row.Listing.Price.Currency,
        row.Listing.Quantity,
        row.Listing.CreatedAt,
        row.Listing.UpdatedAt);

    private sealed class ListingRow
    {
        public required Listing Listing { get; init; }

        public required KnownShop Shop { get; init; }

        public required KnownCard Card { get; init; }
    }
}
