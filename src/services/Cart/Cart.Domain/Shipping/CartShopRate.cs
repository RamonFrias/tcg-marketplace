using BuildingBlocks.SharedKernel;

namespace Cart.Domain.Shipping;

/// <summary>
/// Cópia local do frete fixo de uma loja, mantida pelo ShippingRateChanged do Shipping (ADR 0017). Loja sem cópia usa o
/// frete padrão (<see cref="Carts.ShippingFees.Default"/>). A <see cref="Revision"/> descarta evento velho ou repetido.
/// </summary>
public sealed class CartShopRate
{
    private CartShopRate(Guid shopId, int revision, DateTimeOffset updatedAt)
    {
        ShopId = shopId;
        Revision = revision;
        UpdatedAt = updatedAt;
        Fee = Money.Zero();
    }

    public Guid ShopId { get; private set; }

    public Money Fee { get; private set; }

    public int Revision { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<CartShopRate> Create(Guid shopId, decimal fee, string currency, int revision, DateTimeOffset now)
    {
        var money = Money.Create(fee, currency);
        if (shopId == Guid.Empty || revision < 0 || money.IsFailure || money.Value.Currency != Money.Brazil)
        {
            return Error.Validation("Cart.InvalidShippingRate", "Frete da loja inválido: loja, valor em reais e revisão.");
        }

        return new CartShopRate(shopId, revision, now) { Fee = money.Value };
    }

    /// <summary>Aplica o estado recebido se for mais novo. Falso se era velho ou repetido.</summary>
    public bool ApplyIfNewer(CartShopRate incoming)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        if (incoming.ShopId != ShopId || incoming.Revision <= Revision)
        {
            return false;
        }

        Fee = incoming.Fee;
        Revision = incoming.Revision;
        UpdatedAt = incoming.UpdatedAt;
        return true;
    }
}
