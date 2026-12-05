using BuildingBlocks.SharedKernel;

namespace Inventory.Domain.References;

/// <summary>
/// Cópia local de uma loja do Store, mantida pelo evento ShopRegistered. Serve para validar a loja de uma oferta
/// e mostrar o nome dela nas consultas, sem chamar o Store a cada pedido (consistência eventual).
/// </summary>
public sealed class KnownShop
{
    private KnownShop(Guid shopId, string slug, string name, string city, string state, DateTimeOffset updatedAt)
    {
        ShopId = shopId;
        Slug = slug;
        Name = name;
        City = city;
        State = state;
        UpdatedAt = updatedAt;
    }

    public Guid ShopId { get; private set; }

    public string Slug { get; private set; }

    public string Name { get; private set; }

    public string City { get; private set; }

    public string State { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<KnownShop> Create(Guid shopId, string slug, string name, string city, string state, DateTimeOffset now)
    {
        if (shopId == Guid.Empty || string.IsNullOrWhiteSpace(slug) || string.IsNullOrWhiteSpace(name))
        {
            return KnownReferenceErrors.InvalidShop;
        }

        return new KnownShop(shopId, slug.Trim(), name.Trim(), city?.Trim() ?? string.Empty, state?.Trim() ?? string.Empty, now);
    }

    public void Update(string slug, string name, string city, string state, DateTimeOffset now)
    {
        Slug = slug.Trim();
        Name = name.Trim();
        City = city?.Trim() ?? string.Empty;
        State = state?.Trim() ?? string.Empty;
        UpdatedAt = now;
    }
}
