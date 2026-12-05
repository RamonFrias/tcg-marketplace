using BuildingBlocks.Application;
using BuildingBlocks.SharedKernel;
using Store.Application.Abstractions;
using Store.Domain.Shops;

namespace Store.Application.UseCases.Shops.GetShop;

public sealed record GetShopQuery(Guid Id) : IQuery<ShopResponse>;

public sealed class GetShopHandler(IShopReadService reads) : IQueryHandler<GetShopQuery, ShopResponse>
{
    public async Task<Result<ShopResponse>> Handle(GetShopQuery query, CancellationToken cancellationToken)
    {
        var shop = await reads.GetByIdAsync(query.Id, cancellationToken);
        return shop is null ? ShopErrors.NotFound : shop;
    }
}

/// <summary>Busca pelo endereço amigável (slug), o jeito como a loja aparece na URL.</summary>
public sealed record GetShopBySlugQuery(string Slug) : IQuery<ShopResponse>;

public sealed class GetShopBySlugHandler(IShopReadService reads) : IQueryHandler<GetShopBySlugQuery, ShopResponse>
{
    public async Task<Result<ShopResponse>> Handle(GetShopBySlugQuery query, CancellationToken cancellationToken)
    {
        var slug = (query.Slug ?? string.Empty).Trim().ToLowerInvariant();
        var shop = slug.Length == 0 ? null : await reads.GetBySlugAsync(slug, cancellationToken);
        return shop is null ? ShopErrors.NotFound : shop;
    }
}
