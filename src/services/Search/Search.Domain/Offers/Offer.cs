using BuildingBlocks.SharedKernel;

namespace Search.Domain.Offers;

/// <summary>
/// Cópia local de uma oferta do Inventory, mantida pelo evento ListingUpdated, que traz o estado inteiro e a revisão.
/// O Search guarda a maior revisão que viu: evento repetido ou velho, chegando fora de ordem, não volta o estado.
/// As regras da oferta (faixas de preço e estoque, idiomas aceitos) são do Inventory; aqui só se recusa o que
/// tornaria o documento de busca incoerente.
/// </summary>
public sealed class Offer
{
    private Offer(
        Guid listingId,
        Guid cardId,
        Guid shopId,
        string condition,
        string language,
        bool isFoil,
        string? edition,
        decimal price,
        int quantity,
        int revision,
        DateTimeOffset updatedAt)
    {
        ListingId = listingId;
        CardId = cardId;
        ShopId = shopId;
        Condition = condition;
        Language = language;
        IsFoil = isFoil;
        Edition = edition;
        Price = price;
        Quantity = quantity;
        Revision = revision;
        UpdatedAt = updatedAt;
    }

    public Guid ListingId { get; private set; }

    public Guid CardId { get; private set; }

    public Guid ShopId { get; private set; }

    /// <summary>Sigla da condição (NM, LP, MP, HP, DMG).</summary>
    public string Condition { get; private set; }

    public string Language { get; private set; }

    public bool IsFoil { get; private set; }

    public string? Edition { get; private set; }

    /// <summary>Em reais (o Inventory só aceita BRL).</summary>
    public decimal Price { get; private set; }

    public int Quantity { get; private set; }

    public int Revision { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<Offer> Create(
        Guid listingId,
        Guid cardId,
        Guid shopId,
        string condition,
        string language,
        bool isFoil,
        string? edition,
        decimal price,
        int quantity,
        int revision,
        DateTimeOffset now)
    {
        if (listingId == Guid.Empty
            || cardId == Guid.Empty
            || shopId == Guid.Empty
            || string.IsNullOrWhiteSpace(condition)
            || string.IsNullOrWhiteSpace(language)
            || price <= 0
            || quantity < 0
            || revision < 1)
        {
            return SearchErrors.InvalidOffer;
        }

        return new Offer(
            listingId,
            cardId,
            shopId,
            condition.Trim().ToUpperInvariant(),
            language.Trim().ToUpperInvariant(),
            isFoil,
            string.IsNullOrWhiteSpace(edition) ? null : edition.Trim(),
            price,
            quantity,
            revision,
            now);
    }

    /// <summary>Copia o estado de <paramref name="incoming"/> se a revisão dele for maior. Devolve se aplicou.</summary>
    public bool ApplyIfNewer(Offer incoming)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        if (incoming.ListingId != ListingId)
        {
            throw new ArgumentException("O estado recebido é de outra oferta.", nameof(incoming));
        }

        if (incoming.Revision <= Revision)
        {
            return false;
        }

        CardId = incoming.CardId;
        ShopId = incoming.ShopId;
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
}
