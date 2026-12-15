namespace BuildingBlocks.Contracts.Shipping;

/// <summary>
/// O lojista mudou o frete fixo da loja (ADR 0017). O Cart guarda uma cópia e usa no carrinho e no checkout; a revisão
/// diz qual estado é o mais novo.
/// </summary>
public sealed record ShippingRateChanged(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ShopId,
    decimal Fee,
    string Currency,
    int Revision) : IIntegrationEvent;

/// <summary>O lojista despachou a parte de um pedido, com o código de rastreio. O Notification avisa o cliente.</summary>
public sealed record ShipmentShipped(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ShipmentId,
    Guid OrderId,
    Guid ShopId,
    Guid CustomerId,
    string CustomerEmail,
    string TrackingCode) : IIntegrationEvent;
