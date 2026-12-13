namespace BuildingBlocks.Contracts.Cart;

/// <summary>
/// O cliente fechou o carrinho. O Ordering cria o pedido com este id (<see cref="CheckoutId"/> = id do pedido) e roda a
/// saga do checkout: reserva de estoque, pagamento e confirmação (ADR 0014). Os preços são os que o carrinho mostrou;
/// o Inventory confere preço e estoque na reserva.
/// </summary>
/// <param name="PaymentMethod">"card" ou "pix".</param>
/// <param name="CardToken">Token do cartão simulado (nunca o número). Só no método "card".</param>
/// <param name="Shipping">Frete de cada loja do pedido (um subpedido por loja).</param>
/// <param name="Total">Itens mais frete, na moeda <see cref="Currency"/>.</param>
public sealed record CheckoutRequested(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid CheckoutId,
    Guid CustomerId,
    string CustomerEmail,
    string PaymentMethod,
    string? CardToken,
    IReadOnlyList<CheckoutItem> Items,
    IReadOnlyList<CheckoutShipping> Shipping,
    decimal Total,
    string Currency) : IIntegrationEvent;

/// <summary>Uma linha do carrinho no momento do checkout.</summary>
public sealed record CheckoutItem(Guid ListingId, Guid ShopId, Guid CardId, int Quantity, decimal UnitPrice);

/// <summary>Frete de uma loja.</summary>
public sealed record CheckoutShipping(Guid ShopId, decimal Fee);
