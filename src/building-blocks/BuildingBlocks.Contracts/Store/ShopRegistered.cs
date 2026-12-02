namespace BuildingBlocks.Contracts.Store;

/// <summary>Uma loja nova foi cadastrada. O Inventory guarda a referência para validar as ofertas.</summary>
public sealed record ShopRegistered(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ShopId,
    string Slug,
    string Name,
    string City,
    string State) : IIntegrationEvent;
