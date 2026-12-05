using Microsoft.EntityFrameworkCore;
using Store.Application.Abstractions;
using Store.Domain.Shops;

namespace Store.Infrastructure.Persistence;

internal sealed class ShopRepository(StoreDbContext db) : IShopRepository
{
    public Task<bool> SlugExistsAsync(string slug, CancellationToken cancellationToken)
    {
        var created = Slug.Create(slug);
        if (created.IsFailure)
        {
            return Task.FromResult(false);
        }

        var value = created.Value;
        return db.Shops.AnyAsync(shop => shop.Slug == value, cancellationToken);
    }

    public void Add(Shop shop) => db.Shops.Add(shop);
}
