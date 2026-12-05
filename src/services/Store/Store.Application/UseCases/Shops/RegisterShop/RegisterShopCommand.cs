using System.Text.Json.Serialization;
using BuildingBlocks.Application;

namespace Store.Application.UseCases.Shops.RegisterShop;

/// <summary>
/// Cadastra uma loja. Sem slug, ele nasce do nome. Devolve o id da loja criada. O dono é quem pede (OwnerId vem do
/// token, preenchido pela borda; o corpo não define).
/// </summary>
public sealed record RegisterShopCommand(
    string Name,
    string? Slug,
    string City,
    string State,
    string? Description,
    [property: JsonIgnore] Guid? OwnerId = null) : ICommand<Guid>;
