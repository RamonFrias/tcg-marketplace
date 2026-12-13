using BuildingBlocks.SharedKernel;
using Cart.Domain.Listings;

namespace Cart.Domain.Carts;

/// <summary>O carrinho é do cliente: o id é o id do usuário no Identity (um carrinho por cliente).</summary>
public readonly record struct CartId(Guid Value)
{
    public override string ToString() => Value.ToString();
}

/// <summary>Uma oferta no carrinho e a quantidade desejada. O preço não fica aqui: vem sempre da cópia da oferta.</summary>
public sealed class CartItem
{
    internal CartItem(Guid listingId, Guid shopId, int quantity, DateTimeOffset addedAt)
    {
        ListingId = listingId;
        ShopId = shopId;
        Quantity = quantity;
        AddedAt = addedAt;
    }

    public Guid ListingId { get; private set; }

    /// <summary>Loja da oferta na última vez que o item mudou (a fonte da verdade é a cópia da oferta).</summary>
    public Guid ShopId { get; internal set; }

    public int Quantity { get; internal set; }

    public DateTimeOffset AddedAt { get; private set; }
}

/// <summary>Forma de pagamento escolhida no checkout (o Payment simula as duas).</summary>
public enum PaymentMethod
{
    Card = 1,
    Pix = 2,
}

public static class PaymentMethods
{
    public static bool TryParse(string? value, out PaymentMethod method)
    {
        switch ((value ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "card":
                method = PaymentMethod.Card;
                return true;
            case "pix":
                method = PaymentMethod.Pix;
                return true;
            default:
                method = default;
                return false;
        }
    }

    public static string Code(this PaymentMethod method) => method == PaymentMethod.Card ? "card" : "pix";
}

/// <summary>Linha do pedido no momento do checkout, com o preço que o carrinho mostrou.</summary>
public sealed record CheckoutLine(Guid ListingId, Guid ShopId, Guid CardId, int Quantity, Money UnitPrice)
{
    public Money Total => UnitPrice.Multiply(Quantity);
}

/// <summary>Frete de uma loja do pedido.</summary>
public sealed record ShopShipping(Guid ShopId, Money Fee);

/// <summary>O que o checkout fechou: vira o evento CheckoutRequested.</summary>
public sealed record CheckoutSnapshot(
    Guid CheckoutId,
    PaymentMethod Method,
    string? CardToken,
    IReadOnlyList<CheckoutLine> Lines,
    IReadOnlyList<ShopShipping> Shipping,
    Money Total);

/// <summary>
/// Carrinho do cliente. Guarda só as ofertas e as quantidades; preço e estoque vêm da cópia local das ofertas
/// (<see cref="CartListing"/>). O checkout trava o carrinho até o Ordering confirmar ou cancelar o pedido.
/// </summary>
public sealed class ShoppingCart : AggregateRoot<CartId>
{
    public const int MaxItems = 50;
    public const int MaxQuantityPerItem = 99;
    public const int MaxCardTokenLength = 100;
    public const int MaxIdempotencyKeyLength = 100;

    /// <summary>Checkout sem resposta do Ordering por mais que isso destrava o carrinho (o pedido se perdeu).</summary>
    public static readonly TimeSpan PendingCheckoutTimeout = TimeSpan.FromMinutes(30);

    private readonly List<CartItem> _items = [];

    private ShoppingCart(CartId id, DateTimeOffset updatedAt)
        : base(id)
    {
        UpdatedAt = updatedAt;
    }

    public IReadOnlyList<CartItem> Items => _items.AsReadOnly();

    /// <summary>Checkout em andamento (id do pedido). Enquanto existir, o carrinho não muda.</summary>
    public Guid? PendingCheckoutId { get; private set; }

    public DateTimeOffset? PendingCheckoutAt { get; private set; }

    /// <summary>Idempotency-Key do checkout em andamento: o mesmo pedido repetido devolve o mesmo checkout.</summary>
    public string? PendingCheckoutKey { get; private set; }

    /// <summary>Total do checkout em andamento, para responder a repetição sem recalcular.</summary>
    public decimal? PendingCheckoutTotal { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Token de concorrência otimista: cresce a cada alteração.</summary>
    public int Revision { get; private set; }

    public static ShoppingCart Create(Guid customerId, DateTimeOffset now)
    {
        if (customerId == Guid.Empty)
        {
            throw new ArgumentException("O carrinho precisa do id do cliente.", nameof(customerId));
        }

        return new ShoppingCart(new CartId(customerId), now);
    }

    public bool HasPendingCheckout(DateTimeOffset now) =>
        PendingCheckoutId is not null && PendingCheckoutAt is { } at && now - at < PendingCheckoutTimeout;

    /// <summary>O checkout em andamento foi aberto com esta Idempotency-Key? (repetição do mesmo pedido)</summary>
    public bool IsPendingCheckout(string? idempotencyKey, DateTimeOffset now) =>
        HasPendingCheckout(now) && !string.IsNullOrWhiteSpace(idempotencyKey) && string.Equals(PendingCheckoutKey, idempotencyKey.Trim(), StringComparison.Ordinal);

    /// <summary>Põe a oferta no carrinho com esta quantidade (substitui a anterior).</summary>
    public Result SetItem(CartListing listing, int quantity, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(listing);

        if (HasPendingCheckout(now))
        {
            return Result.Failure(CartErrors.CheckoutInProgress);
        }

        if (quantity is < 1 or > MaxQuantityPerItem)
        {
            return Result.Failure(CartErrors.InvalidQuantity);
        }

        if (quantity > listing.Quantity)
        {
            return Result.Failure(CartErrors.NotEnoughStock(listing.ListingId, listing.Quantity));
        }

        var existing = _items.Find(item => item.ListingId == listing.ListingId);
        if (existing is null)
        {
            if (_items.Count >= MaxItems)
            {
                return Result.Failure(CartErrors.TooManyItems);
            }

            _items.Add(new CartItem(listing.ListingId, listing.ShopId, quantity, now));
        }
        else
        {
            existing.Quantity = quantity;
            existing.ShopId = listing.ShopId;
        }

        Touch(now);
        return Result.Success();
    }

    public Result RemoveItem(Guid listingId, DateTimeOffset now)
    {
        if (HasPendingCheckout(now))
        {
            return Result.Failure(CartErrors.CheckoutInProgress);
        }

        if (_items.RemoveAll(item => item.ListingId == listingId) == 0)
        {
            return Result.Failure(CartErrors.ItemNotFound);
        }

        Touch(now);
        return Result.Success();
    }

    /// <summary>
    /// Fecha o carrinho: confere cada item contra a cópia da oferta, soma itens e frete (um por loja) e trava o carrinho
    /// até o Ordering responder.
    /// </summary>
    public Result<CheckoutSnapshot> StartCheckout(
        Func<Guid, CartListing?> findListing,
        Func<Guid, Money> shippingFee,
        PaymentMethod method,
        string? cardToken,
        DateTimeOffset now,
        string? idempotencyKey = null)
    {
        ArgumentNullException.ThrowIfNull(findListing);
        ArgumentNullException.ThrowIfNull(shippingFee);

        if (HasPendingCheckout(now))
        {
            return CartErrors.CheckoutInProgress;
        }

        if (_items.Count == 0)
        {
            return CartErrors.Empty;
        }

        if (!Enum.IsDefined(method))
        {
            return CartErrors.InvalidPaymentMethod;
        }

        var token = string.IsNullOrWhiteSpace(cardToken) ? null : cardToken.Trim();
        if (method == PaymentMethod.Card && token is null)
        {
            return CartErrors.CardTokenRequired;
        }

        if (token?.Length > MaxCardTokenLength)
        {
            return CartErrors.CardTokenTooLong;
        }

        var key = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim();
        if (key?.Length > MaxIdempotencyKeyLength)
        {
            return CartErrors.IdempotencyKeyTooLong;
        }

        var lines = new List<CheckoutLine>(_items.Count);
        foreach (var item in _items)
        {
            var listing = findListing(item.ListingId);
            if (listing is null)
            {
                return CartErrors.ListingUnavailable(item.ListingId);
            }

            if (listing.Quantity < item.Quantity)
            {
                return CartErrors.NotEnoughStock(item.ListingId, listing.Quantity);
            }

            lines.Add(new CheckoutLine(listing.ListingId, listing.ShopId, listing.CardId, item.Quantity, listing.Price));
        }

        var shipping = lines
            .Select(line => line.ShopId)
            .Distinct()
            .Select(shopId => new ShopShipping(shopId, shippingFee(shopId)))
            .ToList();
        var total = lines.Aggregate(Money.Zero(), (sum, line) => sum.Add(line.Total));
        total = shipping.Aggregate(total, (sum, shop) => sum.Add(shop.Fee));

        var checkoutId = Guid.CreateVersion7(now);
        PendingCheckoutId = checkoutId;
        PendingCheckoutAt = now;
        PendingCheckoutKey = key;
        PendingCheckoutTotal = total.Amount;
        Touch(now);
        return new CheckoutSnapshot(checkoutId, method, method == PaymentMethod.Card ? token : null, lines, shipping, total);
    }

    /// <summary>
    /// Pedido confirmado (OrderConfirmed): tira do carrinho as ofertas compradas e encerra o checkout aberto, se for o
    /// deste pedido. A compra é real mesmo quando o checkout é antigo (a trava venceu e o cliente abriu outro): as ofertas
    /// compradas saem do carrinho e a trava do checkout novo fica. Falso se não havia nada a mudar.
    /// </summary>
    public bool CompleteCheckout(Guid orderId, IReadOnlyCollection<Guid> purchasedListingIds, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(purchasedListingIds);
        var removed = _items.RemoveAll(item => purchasedListingIds.Contains(item.ListingId));
        var closed = ClosePendingCheckout(orderId);
        if (removed == 0 && !closed)
        {
            return false;
        }

        Touch(now);
        return true;
    }

    /// <summary>Pedido cancelado (OrderCancelled): destrava o carrinho, que fica como estava, para o cliente tentar de novo.</summary>
    public bool ReleaseCheckout(Guid orderId, DateTimeOffset now)
    {
        if (!ClosePendingCheckout(orderId))
        {
            return false;
        }

        Touch(now);
        return true;
    }

    private bool ClosePendingCheckout(Guid orderId)
    {
        if (PendingCheckoutId != orderId)
        {
            // Outro checkout já foi aberto depois que a trava deste venceu: não é este que encerra.
            return false;
        }

        PendingCheckoutId = null;
        PendingCheckoutAt = null;
        PendingCheckoutKey = null;
        PendingCheckoutTotal = null;
        return true;
    }

    private void Touch(DateTimeOffset now)
    {
        UpdatedAt = now;
        Revision++;
    }
}
