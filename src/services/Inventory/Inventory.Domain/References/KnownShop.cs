using BuildingBlocks.SharedKernel;

namespace Inventory.Domain.References;

/// <summary>
/// Cópia local de uma loja do Store, mantida pelo evento ShopRegistered. Serve para validar a loja de uma oferta,
/// saber quem é o dono (só ele mexe nas ofertas) e mostrar o nome dela nas consultas, sem chamar o Store a cada pedido
/// (consistência eventual).
/// </summary>
public sealed class KnownShop
{
    private KnownShop(Guid shopId, string slug, string name, string city, string state, Guid? ownerId, DateTimeOffset updatedAt)
    {
        OwnerId = ownerId;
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

    /// <summary>Lojista dono da loja. Nulo (loja do seed ou evento antigo) = só o admin gerencia as ofertas.</summary>
    public Guid? OwnerId { get; private set; }

    public static Result<KnownShop> Create(Guid shopId, string slug, string name, string city, string state, DateTimeOffset now, Guid? ownerId = null)
    {
        if (shopId == Guid.Empty || string.IsNullOrWhiteSpace(slug) || string.IsNullOrWhiteSpace(name))
        {
            return KnownReferenceErrors.InvalidShop;
        }

        return new KnownShop(shopId, slug.Trim(), name.Trim(), city?.Trim() ?? string.Empty, state?.Trim() ?? string.Empty, Normalize(ownerId), now);
    }

    public void Update(string slug, string name, string city, string state, DateTimeOffset now, Guid? ownerId = null)
    {
        OwnerId = Normalize(ownerId) ?? OwnerId;
        Slug = slug.Trim();
        Name = name.Trim();
        City = city?.Trim() ?? string.Empty;
        State = state?.Trim() ?? string.Empty;
        UpdatedAt = now;
    }

    private static Guid? Normalize(Guid? ownerId) => ownerId == Guid.Empty ? null : ownerId;
}
