using BuildingBlocks.SharedKernel;

namespace Inventory.Domain.Listings;

/// <summary>
/// Oferta de uma loja para um card do catálogo: condição, idioma, foil, edição, preço e estoque.
/// Loja e card vêm de outros serviços e são referenciados só pelo id; o Inventory confere se os conhece
/// (referências recebidas por evento) antes de criar a oferta.
/// A reserva de estoque entra com o checkout (Fase 2); aqui o lojista só define a quantidade disponível.
/// </summary>
public sealed class Listing : AggregateRoot<ListingId>
{
    public const int MaxQuantity = 9_999;
    public const int MaxEditionLength = 50;

    private Listing(
        ListingId id,
        Guid shopId,
        Guid cardId,
        CardCondition condition,
        string language,
        bool isFoil,
        string? edition,
        Money price,
        int quantity,
        DateTimeOffset now)
        : base(id)
    {
        ShopId = shopId;
        CardId = cardId;
        Condition = condition;
        Language = language;
        IsFoil = isFoil;
        Edition = edition;
        Price = price;
        Quantity = quantity;
        CreatedAt = now;
        UpdatedAt = now;
        Revision = 1;
    }

    // Usado pelo EF Core: o preço é um tipo complexo e não entra pelo construtor.
    private Listing(ListingId id)
        : base(id)
    {
        Language = string.Empty;
        Price = Money.Zero();
    }

    public Guid ShopId { get; private set; }

    public Guid CardId { get; private set; }

    public CardCondition Condition { get; private set; }

    /// <summary>Sigla do idioma de impressão em maiúsculas (<see cref="CardLanguages"/>).</summary>
    public string Language { get; private set; }

    public bool IsFoil { get; private set; }

    /// <summary>Edição ou variante da impressão (ex.: "1ª edição", "Unlimited"). A coleção já está no card.</summary>
    public string? Edition { get; private set; }

    public Money Price { get; private set; }

    /// <summary>
    /// Unidades disponíveis para venda, sem as que estão reservadas em checkouts abertos (ADR 0016). Zero mantém a oferta
    /// cadastrada, mas esgotada. O lojista define este número; uma reserva devolvida soma por cima dele.
    /// </summary>
    public int Quantity { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>
    /// Cresce a cada alteração (nasce em 1). Serve de token de concorrência otimista e vai no evento ListingUpdated,
    /// para o consumidor saber qual estado é o mais novo.
    /// </summary>
    public int Revision { get; private set; }

    public static Result<Listing> Create(
        Guid shopId,
        Guid cardId,
        CardCondition condition,
        string language,
        bool isFoil,
        string? edition,
        Money price,
        int quantity,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(price);

        if (shopId == Guid.Empty)
        {
            return ListingErrors.ShopRequired;
        }

        if (cardId == Guid.Empty)
        {
            return ListingErrors.CardRequired;
        }

        if (!Enum.IsDefined(condition))
        {
            return ListingErrors.InvalidCondition;
        }

        if (!CardLanguages.TryNormalize(language, out var normalizedLanguage))
        {
            return ListingErrors.InvalidLanguage;
        }

        var normalizedEdition = string.IsNullOrWhiteSpace(edition) ? null : edition.Trim();
        if (normalizedEdition?.Length > MaxEditionLength)
        {
            return ListingErrors.EditionTooLong;
        }

        if (ValidatePrice(price) is { } priceError)
        {
            return priceError;
        }

        if (quantity is < 1 or > MaxQuantity)
        {
            return ListingErrors.InvalidInitialQuantity;
        }

        var listing = new Listing(
            ListingId.New(),
            shopId,
            cardId,
            condition,
            normalizedLanguage,
            isFoil,
            normalizedEdition,
            price,
            quantity,
            now);

        listing.RaiseDomainEvent(new ListingCreated(listing.Id, shopId, cardId, price, quantity, now));
        return listing;
    }

    public Result ChangePrice(Money price, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(price);

        if (ValidatePrice(price) is { } error)
        {
            return Result.Failure(error);
        }

        if (price == Price)
        {
            return Result.Success();
        }

        var old = Price;
        Price = price;
        Touch(now);
        RaiseDomainEvent(new ListingPriceChanged(Id, old, price, now));
        return Result.Success();
    }

    /// <summary>Define o disponível. Unidades reservadas não entram na conta: se o pedido for cancelado, elas voltam.</summary>
    public Result ChangeQuantity(int quantity, DateTimeOffset now)
    {
        if (quantity is < 0 or > MaxQuantity)
        {
            return Result.Failure(ListingErrors.InvalidQuantity);
        }

        if (quantity == Quantity)
        {
            return Result.Success();
        }

        var old = Quantity;
        Quantity = quantity;
        Touch(now);
        RaiseDomainEvent(new ListingStockChanged(Id, old, quantity, now));
        return Result.Success();
    }

    /// <summary>
    /// Tira <paramref name="quantity"/> do disponível para um pedido (reserva do checkout). O disponível é o que sobra
    /// para os outros clientes; se a reserva for devolvida, <see cref="Release"/> põe de volta.
    /// </summary>
    public Result Reserve(int quantity, DateTimeOffset now)
    {
        if (quantity < 1)
        {
            return Result.Failure(ListingErrors.InvalidQuantity);
        }

        if (quantity > Quantity)
        {
            return Result.Failure(ListingErrors.InsufficientStock);
        }

        var old = Quantity;
        Quantity -= quantity;
        Touch(now);
        RaiseDomainEvent(new ListingStockChanged(Id, old, Quantity, now));
        return Result.Success();
    }

    /// <summary>Devolve ao disponível o que uma reserva tinha tirado (pedido cancelado ou reserva vencida).</summary>
    public void Release(int quantity, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);

        var old = Quantity;
        // O lojista pode ter mudado o estoque no meio; o teto continua valendo.
        Quantity = Math.Min(MaxQuantity, Quantity + quantity);
        Touch(now);
        RaiseDomainEvent(new ListingStockChanged(Id, old, Quantity, now));
    }

    private void Touch(DateTimeOffset now)
    {
        UpdatedAt = now;
        Revision++;
    }

    private static Error? ValidatePrice(Money price)
    {
        if (price.Currency != Money.Brazil)
        {
            return ListingErrors.UnsupportedCurrency;
        }

        return price.Amount <= 0 ? ListingErrors.PriceMustBePositive : null;
    }
}
