using Search.Domain.Cards;
using Search.Domain.Offers;

namespace Search.Domain.Documents;

/// <summary>
/// O que vai para o índice do OpenSearch: um documento por card (ADR 0011), com os dados do card e o resumo das
/// ofertas com estoque. As ofertas também vão uma a uma (campo nested), para os filtros de condição, idioma, foil e
/// preço valerem para a mesma oferta, e não para ofertas diferentes do mesmo card.
/// </summary>
public sealed record CardDocument(
    Guid CardId,
    string Game,
    string SetCode,
    string SetName,
    string CollectorNumber,
    string Name,
    string Rarity,
    string? ImageUrl,
    decimal? MinPrice,
    int ShopCount,
    int OfferCount,
    int TotalQuantity,
    IReadOnlyList<string> Conditions,
    IReadOnlyList<string> Languages,
    bool HasFoil,
    bool InStock,
    IReadOnlyList<CardDocumentOffer> Offers,
    DateTimeOffset UpdatedAt)
{
    /// <summary>Da melhor para a pior conservação; sigla desconhecida vai para o fim.</summary>
    public static readonly IReadOnlyList<string> ConditionOrder = ["NM", "LP", "MP", "HP", "DMG"];

    public static CardDocument Build(CatalogCard card, IEnumerable<Offer> offers, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(offers);

        // Esgotada não aparece na busca: o comprador não consegue comprar.
        var available = offers
            .Where(offer => offer.CardId == card.CardId && offer.Quantity > 0)
            .OrderBy(offer => offer.Price)
            .ThenBy(offer => offer.ListingId)
            .Select(offer => new CardDocumentOffer(
                offer.ListingId,
                offer.ShopId,
                offer.Condition,
                offer.Language,
                offer.IsFoil,
                offer.Price,
                offer.Quantity))
            .ToList();

        return new CardDocument(
            card.CardId,
            card.Game,
            card.SetCode,
            card.SetName,
            card.CollectorNumber,
            card.Name,
            card.Rarity,
            card.ImageUrl,
            available.Count == 0 ? null : available[0].Price,
            available.Select(offer => offer.ShopId).Distinct().Count(),
            available.Count,
            available.Sum(offer => offer.Quantity),
            available.Select(offer => offer.Condition).Distinct().OrderBy(ConditionRank).ThenBy(c => c, StringComparer.Ordinal).ToList(),
            available.Select(offer => offer.Language).Distinct().Order(StringComparer.Ordinal).ToList(),
            available.Exists(offer => offer.IsFoil),
            available.Count > 0,
            available,
            now);
    }

    private static int ConditionRank(string condition)
    {
        var index = ConditionOrder.ToList().IndexOf(condition);
        return index < 0 ? int.MaxValue : index;
    }
}

public sealed record CardDocumentOffer(
    Guid ListingId,
    Guid ShopId,
    string Condition,
    string Language,
    bool IsFoil,
    decimal Price,
    int Quantity);
