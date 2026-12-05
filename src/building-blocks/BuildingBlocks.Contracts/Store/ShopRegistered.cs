namespace BuildingBlocks.Contracts.Store;

/// <summary>
/// Uma loja nova foi cadastrada. O Inventory guarda a referência para validar as ofertas e o dono delas.
/// OwnerId entrou depois (ADR 0013), opcional: evento antigo ou loja do seed chega sem dono, e só o admin a gerencia.
/// </summary>
public sealed record ShopRegistered(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ShopId,
    string Slug,
    string Name,
    string City,
    string State,
    Guid? OwnerId = null) : IIntegrationEvent;
