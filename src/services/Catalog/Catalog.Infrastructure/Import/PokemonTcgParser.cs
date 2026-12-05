using System.Text.Json;
using Catalog.Application.Abstractions;

namespace Catalog.Infrastructure.Import;

/// <summary>Uma página de /v2/cards da pokemontcg.io e se há mais páginas depois dela.</summary>
public sealed record PokemonTcgPage(IReadOnlyList<ImportedCard> Cards, bool HasMore);

/// <summary>
/// Converte o JSON da pokemontcg.io. Função pura, testada com respostas gravadas.
/// - Coleção: set.id (código) e set.name.
/// - Raridade: vem como texto ("Rare Holo"); card sem raridade (alguns promos) fica "Promo".
/// - Imagem: images.small.
/// </summary>
public static class PokemonTcgParser
{
    public const string MissingRarity = "Promo";

    public static PokemonTcgPage ParsePage(JsonElement root, int page, int pageSize)
    {
        var cards = new List<ImportedCard>();
        if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
        {
            foreach (var card in data.EnumerateArray())
            {
                cards.Add(ParseCard(card));
            }
        }

        var total = root.TryGetProperty("totalCount", out var totalCount) && totalCount.TryGetInt32(out var value) ? value : 0;
        return new PokemonTcgPage(cards, cards.Count > 0 && (long)page * pageSize < total);
    }

    public static ImportedCard ParseCard(JsonElement card)
    {
        card.TryGetProperty("set", out var set);
        card.TryGetProperty("images", out var images);
        var rarity = Text(card, "rarity");
        var image = Text(images, "small");

        return new ImportedCard(
            Text(set, "id"),
            Text(set, "name"),
            Text(card, "number"),
            Text(card, "name"),
            rarity.Length == 0 ? MissingRarity : rarity,
            image.Length == 0 ? null : image);
    }

    private static string Text(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(property, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
}
