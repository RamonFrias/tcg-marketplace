using BuildingBlocks.SharedKernel;

namespace Inventory.Domain.References;

/// <summary>
/// Cópia local de um card do Catalog, mantida pelo evento CardRegistered. Serve para validar o card de uma oferta
/// e mostrar nome, jogo e coleção nas consultas, sem chamar o Catalog a cada pedido (consistência eventual).
/// </summary>
public sealed class KnownCard
{
    private KnownCard(
        Guid cardId,
        string game,
        string setCode,
        string setName,
        string collectorNumber,
        string name,
        DateTimeOffset updatedAt)
    {
        CardId = cardId;
        Game = game;
        SetCode = setCode;
        SetName = setName;
        CollectorNumber = collectorNumber;
        Name = name;
        UpdatedAt = updatedAt;
    }

    public Guid CardId { get; private set; }

    public string Game { get; private set; }

    public string SetCode { get; private set; }

    public string SetName { get; private set; }

    public string CollectorNumber { get; private set; }

    public string Name { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<KnownCard> Create(
        Guid cardId,
        string game,
        string setCode,
        string setName,
        string collectorNumber,
        string name,
        DateTimeOffset now)
    {
        if (cardId == Guid.Empty || string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(name))
        {
            return KnownReferenceErrors.InvalidCard;
        }

        return new KnownCard(
            cardId,
            game.Trim(),
            setCode?.Trim() ?? string.Empty,
            setName?.Trim() ?? string.Empty,
            collectorNumber?.Trim() ?? string.Empty,
            name.Trim(),
            now);
    }

    public void Update(string game, string setCode, string setName, string collectorNumber, string name, DateTimeOffset now)
    {
        Game = game.Trim();
        SetCode = setCode?.Trim() ?? string.Empty;
        SetName = setName?.Trim() ?? string.Empty;
        CollectorNumber = collectorNumber?.Trim() ?? string.Empty;
        Name = name.Trim();
        UpdatedAt = now;
    }
}

public static class KnownReferenceErrors
{
    public static readonly Error InvalidShop =
        Error.Validation("KnownShop.Invalid", "O evento da loja chegou sem id, slug ou nome.");

    public static readonly Error InvalidCard =
        Error.Validation("KnownCard.Invalid", "O evento do card chegou sem id, jogo ou nome.");
}
