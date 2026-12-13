namespace BuildingBlocks.Contracts.Inventory;

/// <summary>O estoque do pedido inteiro foi reservado até <see cref="ExpiresAt"/> (20 min, ADR 0016).</summary>
public sealed record StockReserved(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid OrderId,
    DateTimeOffset ExpiresAt) : IIntegrationEvent;

/// <summary>
/// A reserva foi recusada e nada foi reservado. <see cref="Reason"/> é o código (Inventory.InsufficientStock,
/// Inventory.PriceChanged, Inventory.ListingNotFound, Inventory.InvalidReservation); <see cref="ListingIds"/> diz quais
/// ofertas causaram a recusa.
/// </summary>
public sealed record StockReservationRejected(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid OrderId,
    string Reason,
    string Message,
    IReadOnlyList<Guid> ListingIds) : IIntegrationEvent;
