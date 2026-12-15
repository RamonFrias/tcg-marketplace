namespace BuildingBlocks.Contracts.Ordering;

/// <summary>
/// O Ordering pede a reserva do estoque do pedido (primeiro passo da saga do checkout, ADR 0016). O Inventory reserva
/// tudo ou nada, confere o preço de cada item e responde StockReserved ou StockReservationRejected.
/// </summary>
public sealed record StockReservationRequested(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid OrderId,
    IReadOnlyList<StockReservationItem> Items) : IIntegrationEvent;

/// <summary>Uma oferta do pedido, com o preço que o cliente viu (a reserva recusa se o preço mudou).</summary>
public sealed record StockReservationItem(Guid ListingId, int Quantity, decimal UnitPrice);
