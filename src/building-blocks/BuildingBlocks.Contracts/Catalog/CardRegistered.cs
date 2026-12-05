namespace BuildingBlocks.Contracts.Catalog;

/// <summary>Um card novo entrou no catálogo. O Inventory guarda a referência para validar as ofertas.</summary>
public sealed record CardRegistered(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid CardId,
    string Game,
    string SetCode,
    string SetName,
    string CollectorNumber,
    string Name,
    string Rarity,
    string? ImageUrl) : IIntegrationEvent;
