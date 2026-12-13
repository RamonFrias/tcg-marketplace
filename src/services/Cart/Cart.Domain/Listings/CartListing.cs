using BuildingBlocks.SharedKernel;
using Cart.Domain.Carts;

namespace Cart.Domain.Listings;

/// <summary>
/// Cópia local de uma oferta do Inventory, mantida pelo evento ListingUpdated. Dá ao carrinho preço e estoque sem chamar
/// o Inventory a cada pedido (consistência eventual). A <see cref="Revision"/> descarta evento velho ou repetido.
/// </summary>
public sealed class CartListing
{
    public const int MaxLanguageLength = 2;
    public const int MaxConditionLength = 3;
    public const int MaxEditionLength = 50;

    private CartListing(
        Guid listingId,
        Guid shopId,
        Guid cardId,
        string condition,
        string language,
        bool isFoil,
        string? edition,
        Money price,
        int quantity,
        int revision,
        DateTimeOffset updatedAt)
    {
        ListingId = listingId;
        ShopId = shopId;
        CardId = cardId;
        Condition = condition;
        Language = language;
        IsFoil = isFoil;
        Edition = edition;
        Price = price;
        Quantity = quantity;
        Revision = revision;
        UpdatedAt = updatedAt;
    }

    // Usado pelo EF Core: o preço é um tipo complexo e não entra pelo construtor.
    private CartListing()
    {
        Condition = string.Empty;
        Language = string.Empty;
        Price = Money.Zero();
    }

    public Guid ListingId { get; private set; }

    public Guid ShopId { get; private set; }

    public Guid CardId { get; private set; }

    public string Condition { get; private set; }

    public string Language { get; private set; }

    public bool IsFoil { get; private set; }

    public string? Edition { get; private set; }

    public Money Price { get; private set; }

    /// <summary>Unidades disponíveis no Inventory quando o evento saiu.</summary>
    public int Quantity { get; private set; }

    public int Revision { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<CartListing> Create(
        Guid listingId,
        Guid shopId,
        Guid cardId,
        string condition,
        string language,
        bool isFoil,
        string? edition,
        decimal price,
        string currency,
        int quantity,
        int revision,
        DateTimeOffset now)
    {
        if (listingId == Guid.Empty || shopId == Guid.Empty || cardId == Guid.Empty || revision < 1 || quantity < 0)
        {
            return CartErrors.InvalidListing;
        }

        if (!string.Equals(currency, Money.Brazil, StringComparison.OrdinalIgnoreCase))
        {
            return CartErrors.UnsupportedCurrency;
        }

        var money = Money.Create(price, currency);
        if (money.IsFailure || money.Value.Amount <= 0)
        {
            return CartErrors.InvalidListing;
        }

        var trimmedEdition = string.IsNullOrWhiteSpace(edition) ? null : edition.Trim();
        return new CartListing(
            listingId,
            shopId,
            cardId,
            Truncate((condition ?? string.Empty).Trim().ToUpperInvariant(), MaxConditionLength),
            Truncate((language ?? string.Empty).Trim().ToUpperInvariant(), MaxLanguageLength),
            isFoil,
            trimmedEdition is null ? null : Truncate(trimmedEdition, MaxEditionLength),
            money.Value,
            quantity,
            revision,
            now);
    }

    /// <summary>Copia o estado de <paramref name="incoming"/> se a revisão dele for mais nova. Devolve se mudou.</summary>
    public bool ApplyIfNewer(CartListing incoming)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        if (incoming.ListingId != ListingId || incoming.Revision <= Revision)
        {
            return false;
        }

        ShopId = incoming.ShopId;
        CardId = incoming.CardId;
        Condition = incoming.Condition;
        Language = incoming.Language;
        IsFoil = incoming.IsFoil;
        Edition = incoming.Edition;
        Price = incoming.Price;
        Quantity = incoming.Quantity;
        Revision = incoming.Revision;
        UpdatedAt = incoming.UpdatedAt;
        return true;
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
