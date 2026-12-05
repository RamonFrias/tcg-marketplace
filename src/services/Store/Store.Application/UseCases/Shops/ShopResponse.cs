namespace Store.Application.UseCases.Shops;

public sealed record ShopResponse(
    Guid Id,
    string Name,
    string Slug,
    string City,
    string State,
    string? Description,
    DateTimeOffset RegisteredAt,
    Guid? OwnerId = null);
