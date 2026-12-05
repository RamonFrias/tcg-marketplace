using BuildingBlocks.SharedKernel;

namespace Inventory.Domain.Listings;

public sealed record ListingCreated(
    ListingId ListingId,
    Guid ShopId,
    Guid CardId,
    Money Price,
    int Quantity,
    DateTimeOffset OccurredAt) : IDomainEvent;

public sealed record ListingPriceChanged(
    ListingId ListingId,
    Money OldPrice,
    Money NewPrice,
    DateTimeOffset OccurredAt) : IDomainEvent;

public sealed record ListingStockChanged(
    ListingId ListingId,
    int OldQuantity,
    int NewQuantity,
    DateTimeOffset OccurredAt) : IDomainEvent;
