using Microsoft.EntityFrameworkCore;
using Search.Application.Abstractions;
using Search.Domain.Cards;
using Search.Domain.Offers;

namespace Search.Infrastructure.Persistence;

internal sealed class SearchStore(SearchDbContext db) : ISearchStore
{
    public Task<CatalogCard?> FindCardAsync(Guid cardId, CancellationToken cancellationToken) =>
        db.Cards.FirstOrDefaultAsync(card => card.CardId == cardId, cancellationToken);

    public void AddCard(CatalogCard card) => db.Cards.Add(card);

    public Task<Offer?> FindOfferAsync(Guid listingId, CancellationToken cancellationToken) =>
        db.Offers.FirstOrDefaultAsync(offer => offer.ListingId == listingId, cancellationToken);

    public void AddOffer(Offer offer) => db.Offers.Add(offer);

    public async Task<IReadOnlyList<CatalogCard>> GetCardsAsync(IReadOnlyCollection<Guid> cardIds, CancellationToken cancellationToken) =>
        await db.Cards.AsNoTracking().Where(card => cardIds.Contains(card.CardId)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Offer>> GetOffersAsync(IReadOnlyCollection<Guid> cardIds, CancellationToken cancellationToken) =>
        await db.Offers.AsNoTracking().Where(offer => cardIds.Contains(offer.CardId)).ToListAsync(cancellationToken);
}
