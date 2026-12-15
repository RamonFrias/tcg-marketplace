namespace BuildingBlocks.Contracts.Ordering;

/// <summary>
/// O pedido foi confirmado (estoque reservado e pagamento aprovado). O Inventory efetiva a reserva, o Cart esvazia o
/// carrinho, o Shipping cria um envio por subpedido e o Notification avisa o cliente (ADR 0016).
/// </summary>
public sealed record OrderConfirmed(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid OrderId,
    Guid CustomerId,
    string CustomerEmail,
    IReadOnlyList<ConfirmedSubOrder> SubOrders,
    decimal Total,
    string Currency) : IIntegrationEvent;

/// <summary>A parte do pedido de uma loja: itens e frete.</summary>
public sealed record ConfirmedSubOrder(Guid ShopId, IReadOnlyList<ConfirmedItem> Items, decimal ShippingFee, decimal Total);

public sealed record ConfirmedItem(Guid ListingId, Guid CardId, int Quantity, decimal UnitPrice);

/// <summary>
/// O pedido foi cancelado: faltou estoque, o pagamento foi recusado ou um passo não respondeu a tempo. O Inventory
/// devolve a reserva (se houver), o Cart destrava o carrinho e o Notification avisa o cliente.
/// </summary>
/// <param name="Reason">Código do motivo (ex.: Inventory.InsufficientStock, Payment.CardDeclined, Ordering.Timeout).</param>
public sealed record OrderCancelled(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid OrderId,
    Guid CustomerId,
    string CustomerEmail,
    string Reason,
    string Message) : IIntegrationEvent;
