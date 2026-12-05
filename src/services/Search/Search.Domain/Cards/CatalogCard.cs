using BuildingBlocks.SharedKernel;

namespace Search.Domain.Cards;

/// <summary>
/// Cópia local de um card do Catalog, mantida pelo evento CardRegistered. É a parte "o que é o card" do documento
/// de busca; a parte "quem vende e por quanto" vem das <see cref="Offers.Offer"/>.
/// </summary>
public sealed class CatalogCard
{
    private CatalogCard(Guid cardId, string game, string name, DateTimeOffset updatedAt)
    {
        CardId = cardId;
        Game = game;
        Name = name;
        SetCode = string.Empty;
        SetName = string.Empty;
        CollectorNumber = string.Empty;
        Rarity = string.Empty;
        UpdatedAt = updatedAt;
    }

    public Guid CardId { get; private set; }

    /// <summary>Nome do jogo como o Catalog publica (ex.: Magic, Pokemon).</summary>
    public string Game { get; private set; }

    public string SetCode { get; private set; }

    public string SetName { get; private set; }

    public string CollectorNumber { get; private set; }

    public string Name { get; private set; }

    public string Rarity { get; private set; }

    public string? ImageUrl { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<CatalogCard> Create(
        Guid cardId,
        string game,
        string setCode,
        string setName,
        string collectorNumber,
        string name,
        string rarity,
        string? imageUrl,
        DateTimeOffset now)
    {
        if (cardId == Guid.Empty || string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(name))
        {
            return SearchErrors.InvalidCard;
        }

        var card = new CatalogCard(cardId, game.Trim(), name.Trim(), now);
        card.Update(game, setCode, setName, collectorNumber, name, rarity, imageUrl, now);
        return card;
    }

    /// <summary>Última entrega vence: hoje só existe o CardRegistered (ADR 0010).</summary>
    public void Update(
        string game,
        string setCode,
        string setName,
        string collectorNumber,
        string name,
        string rarity,
        string? imageUrl,
        DateTimeOffset now)
    {
        Game = game.Trim();
        SetCode = setCode?.Trim() ?? string.Empty;
        SetName = setName?.Trim() ?? string.Empty;
        CollectorNumber = collectorNumber?.Trim() ?? string.Empty;
        Name = name.Trim();
        Rarity = rarity?.Trim() ?? string.Empty;
        ImageUrl = string.IsNullOrWhiteSpace(imageUrl) ? null : imageUrl.Trim();
        UpdatedAt = now;
    }
}
