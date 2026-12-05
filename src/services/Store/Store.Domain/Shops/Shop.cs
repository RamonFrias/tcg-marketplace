using BuildingBlocks.SharedKernel;

namespace Store.Domain.Shops;

/// <summary>
/// Loja que vende cards no marketplace. As ofertas (card, condição, preço, estoque) ficam no Inventory, que referencia a
/// loja pelo id. Chama-se Shop, e não Store, para não colidir com o namespace raiz do serviço (Store.*).
/// </summary>
public sealed class Shop : AggregateRoot<ShopId>
{
    public const int MaxNameLength = 120;
    public const int MaxCityLength = 100;
    public const int MaxDescriptionLength = 1000;

    private Shop(ShopId id, string name, Slug slug, string city, string state, string? description, Guid? ownerId, DateTimeOffset registeredAt)
        : base(id)
    {
        OwnerId = ownerId;
        Name = name;
        Slug = slug;
        City = city;
        State = state;
        Description = description;
        RegisteredAt = registeredAt;
    }

    public string Name { get; private set; }

    /// <summary>Endereço único da loja na URL; gerado pelo nome quando não é informado.</summary>
    public Slug Slug { get; private set; }

    public string City { get; private set; }

    /// <summary>Sigla da UF em maiúsculas.</summary>
    public string State { get; private set; }

    public string? Description { get; private set; }

    public DateTimeOffset RegisteredAt { get; private set; }

    /// <summary>Lojista dono da loja (id do usuário no Identity). Loja do seed não tem dono: só o admin gerencia.</summary>
    public Guid? OwnerId { get; private set; }

    public static Result<Shop> Create(
        string name,
        string? slug,
        string city,
        string state,
        string? description,
        DateTimeOffset now,
        Guid? ownerId = null)
    {
        var normalizedName = Clean(name);
        var normalizedCity = Clean(city);
        var normalizedDescription = string.IsNullOrWhiteSpace(description) ? null : description.Trim();

        var error =
            Required(normalizedName, ShopErrors.NameRequired, nameof(Name), MaxNameLength)
            ?? Required(normalizedCity, ShopErrors.CityRequired, nameof(City), MaxCityLength)
            ?? (normalizedDescription?.Length > MaxDescriptionLength ? ShopErrors.TooLong(nameof(Description), MaxDescriptionLength) : null);
        if (error is not null)
        {
            return error;
        }

        if (!BrazilianStates.TryNormalize(state, out var normalizedState))
        {
            return ShopErrors.InvalidState;
        }

        // Slug informado manda; sem ele, nasce do nome. Slug informado inválido é erro, não cai para o nome.
        var createdSlug = string.IsNullOrWhiteSpace(slug) ? Slug.FromName(normalizedName) : Slug.Create(slug);
        if (createdSlug.IsFailure)
        {
            return createdSlug.Error;
        }

        var shop = new Shop(
            ShopId.New(),
            normalizedName,
            createdSlug.Value,
            normalizedCity,
            normalizedState,
            normalizedDescription,
            ownerId == Guid.Empty ? null : ownerId,
            now);

        shop.RaiseDomainEvent(new ShopRegistered(shop.Id, shop.Slug.Value, shop.Name, now));
        return shop;
    }

    private static string Clean(string? value) => value?.Trim() ?? string.Empty;

    private static Error? Required(string value, Error whenEmpty, string field, int max)
    {
        if (value.Length == 0)
        {
            return whenEmpty;
        }

        return value.Length > max ? ShopErrors.TooLong(field, max) : null;
    }
}
