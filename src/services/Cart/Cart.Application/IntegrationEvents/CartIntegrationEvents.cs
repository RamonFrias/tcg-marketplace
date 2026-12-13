using BuildingBlocks.Contracts.Cart;
using Cart.Domain.Carts;

namespace Cart.Application.IntegrationEvents;

/// <summary>Traduz o checkout do domínio para o contrato público.</summary>
public static class CartIntegrationEvents
{
    public static CheckoutRequested CheckoutRequested(CheckoutSnapshot checkout, Guid customerId, string customerEmail, DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(checkout);

        return new CheckoutRequested(
            Guid.CreateVersion7(occurredAt),
            occurredAt,
            checkout.CheckoutId,
            customerId,
            customerEmail,
            checkout.Method.Code(),
            checkout.CardToken,
            [.. checkout.Lines.Select(line => new CheckoutItem(line.ListingId, line.ShopId, line.CardId, line.Quantity, line.UnitPrice.Amount))],
            [.. checkout.Shipping.Select(shop => new CheckoutShipping(shop.ShopId, shop.Fee.Amount))],
            checkout.Total.Amount,
            checkout.Total.Currency);
    }
}
