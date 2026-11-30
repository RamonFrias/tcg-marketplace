using System.Text.Json;
using BuildingBlocks.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Store.Domain.Shops;
using Store.Infrastructure.Persistence;

namespace Store.Infrastructure.Seed;

/// <summary>Lojas de exemplo (fictícias) para desenvolvimento local. Entram só quando a tabela está vazia.</summary>
public static class StoreSeed
{
    private const string ResourceName = "Store.Infrastructure.Seed.shops.json";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static IReadOnlyList<SeedShop> Load()
    {
        using var stream = typeof(StoreSeed).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Recurso {ResourceName} não encontrado no assembly.");
        return JsonSerializer.Deserialize<List<SeedShop>>(stream, JsonOptions) ?? [];
    }

    internal static async Task SeedAsync(StoreDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await db.Shops.AnyAsync(cancellationToken))
        {
            return;
        }

        var now = clock.GetUtcNow();
        foreach (var seed in Load())
        {
            var shop = seed.ToShop(now);
            if (shop.IsSuccess)
            {
                shop.Value.ClearDomainEvents();
                db.Shops.Add(shop.Value);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}

public sealed record SeedShop(string Name, string? Slug, string City, string State, string? Description)
{
    public Result<Shop> ToShop(DateTimeOffset now) => Shop.Create(Name, Slug, City, State, Description, now);
}
