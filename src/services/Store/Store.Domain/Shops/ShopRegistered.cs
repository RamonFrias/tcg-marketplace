using BuildingBlocks.SharedKernel;

namespace Store.Domain.Shops;

public sealed record ShopRegistered(ShopId ShopId, string Slug, string Name, DateTimeOffset OccurredAt) : IDomainEvent;
