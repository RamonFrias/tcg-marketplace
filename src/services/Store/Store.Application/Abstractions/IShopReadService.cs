using BuildingBlocks.Application;
using Store.Application.UseCases.Shops;

namespace Store.Application.Abstractions;

/// <summary>Leitura direta para a API (CQRS leve): projeta do banco para o DTO sem carregar o agregado.</summary>
public interface IShopReadService
{
    Task<ShopResponse?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    Task<ShopResponse?> GetBySlugAsync(string slug, CancellationToken cancellationToken);

    Task<PagedResult<ShopResponse>> ListAsync(ShopFilter filter, CancellationToken cancellationToken);
}

/// <summary>Filtro já normalizado: UF em maiúsculas, textos sem espaços nas pontas, vazios como null.</summary>
public sealed record ShopFilter(string? State, string? City, string? Name, int Page, int PageSize);
