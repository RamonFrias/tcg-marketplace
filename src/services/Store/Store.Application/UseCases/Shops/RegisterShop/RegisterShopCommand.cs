using BuildingBlocks.Application;

namespace Store.Application.UseCases.Shops.RegisterShop;

/// <summary>Cadastra uma loja. Sem slug, ele nasce do nome. Devolve o id da loja criada.</summary>
public sealed record RegisterShopCommand(
    string Name,
    string? Slug,
    string City,
    string State,
    string? Description) : ICommand<Guid>;
