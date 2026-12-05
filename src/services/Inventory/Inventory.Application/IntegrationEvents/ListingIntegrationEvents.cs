using BuildingBlocks.Contracts.Inventory;
using Inventory.Domain.Listings;

namespace Inventory.Application.IntegrationEvents;

/// <summary>Traduz a oferta para o contrato público, com o estado inteiro e a revisão.</summary>
public static class ListingIntegrationEvents
{
    public static ListingUpdated Updated(Listing listing, DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(listing);

        return new ListingUpdated(
            Guid.CreateVersion7(occurredAt),
            occurredAt,
            listing.Id.Value,
            listing.ShopId,
            listing.CardId,
            listing.Condition.Code(),
            listing.Language,
            listing.IsFoil,
            listing.Edition,
            listing.Price.Amount,
            listing.Price.Currency,
            listing.Quantity,
            listing.Revision);
    }
}
