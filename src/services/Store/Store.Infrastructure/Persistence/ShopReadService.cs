using BuildingBlocks.Application;
using Microsoft.EntityFrameworkCore;
using Store.Application.Abstractions;
using Store.Application.UseCases.Shops;
using Store.Domain.Shops;

namespace Store.Infrastructure.Persistence;

internal sealed class ShopReadService(StoreDbContext db) : IShopReadService
{
    public async Task<ShopResponse?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        var shopId = new ShopId(id);
        var shop = await db.Shops.AsNoTracking().FirstOrDefaultAsync(s => s.Id == shopId, cancellationToken);
        return shop is null ? null : ToResponse(shop);
    }

    public async Task<ShopResponse?> GetBySlugAsync(string slug, CancellationToken cancellationToken)
    {
        var created = Slug.Create(slug);
        if (created.IsFailure)
        {
            return null; // slug fora do formato nunca existe no banco
        }

        var value = created.Value;
        var shop = await db.Shops.AsNoTracking().FirstOrDefaultAsync(s => s.Slug == value, cancellationToken);
        return shop is null ? null : ToResponse(shop);
    }

    public async Task<PagedResult<ShopResponse>> ListAsync(ShopFilter filter, CancellationToken cancellationToken)
    {
        var query = db.Shops.AsNoTracking();

        if (filter.State is { } state)
        {
            query = query.Where(s => s.State == state);
        }

        if (filter.City is { } city)
        {
            query = query.Where(s => EF.Functions.ILike(s.City, EscapeLike(city)));
        }

        if (filter.Name is { } name)
        {
            var pattern = $"%{EscapeLike(name)}%";
            query = query.Where(s => EF.Functions.ILike(s.Name, pattern));
        }

        var total = await query.CountAsync(cancellationToken);
        var shops = await query
            .OrderBy(s => s.Name)
            .ThenBy(s => s.Id)
            .Skip((filter.Page - 1) * filter.PageSize)
            .Take(filter.PageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<ShopResponse>([.. shops.Select(ToResponse)], filter.Page, filter.PageSize, total);
    }

    private static ShopResponse ToResponse(Shop shop) =>
        new(shop.Id.Value, shop.Name, shop.Slug.Value, shop.City, shop.State, shop.Description, shop.RegisteredAt, shop.OwnerId);

    // O texto do usuário não pode virar curinga do LIKE (% e _), e a barra é o escape padrão do Postgres.
    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
}
