namespace Inventory.Application.UseCases.Listings;

/// <summary>Oferta como a API devolve: dados da oferta mais nome da loja e do card, para quem lista não precisar de outra chamada.</summary>
public sealed record ListingResponse(
    Guid Id,
    Guid ShopId,
    string ShopName,
    string ShopSlug,
    Guid CardId,
    string CardName,
    string Game,
    string SetCode,
    string CollectorNumber,
    string Condition,
    string Language,
    bool Foil,
    string? Edition,
    decimal Price,
    string Currency,
    int Quantity,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);
