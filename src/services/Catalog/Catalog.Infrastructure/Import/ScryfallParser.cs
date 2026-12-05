using System.Globalization;
using System.Text.Json;
using Catalog.Application.Abstractions;

namespace Catalog.Infrastructure.Import;

/// <summary>Uma página da busca da Scryfall (/cards/search), já convertida para o card canônico.</summary>
public sealed record ScryfallPage(IReadOnlyList<ImportedCard> Cards, Uri? NextPage);

/// <summary>
/// Converte o JSON da Scryfall. Função pura, testada com respostas gravadas.
/// - Raridade: "common" vira "Common"; "mythic" vira "Mythic".
/// - Imagem: image_uris.normal; card de duas faces (transform, MDFC) não tem image_uris na raiz e usa a da primeira face.
/// - Nome: o da raiz, que já junta as faces ("Delver of Secrets // Insectile Aberration").
/// </summary>
public static class ScryfallParser
{
    public static ScryfallPage ParsePage(JsonElement root)
    {
        var cards = new List<ImportedCard>();
        if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
        {
            foreach (var card in data.EnumerateArray())
            {
                cards.Add(ParseCard(card));
            }
        }

        Uri? next = null;
        if (root.TryGetProperty("has_more", out var hasMore) && hasMore.ValueKind == JsonValueKind.True
            && Uri.TryCreate(Text(root, "next_page"), UriKind.Absolute, out var nextPage))
        {
            next = nextPage;
        }

        return new ScryfallPage(cards, next);
    }

    public static ImportedCard ParseCard(JsonElement card) => new(
        Text(card, "set"),
        Text(card, "set_name"),
        Text(card, "collector_number"),
        Text(card, "name"),
        Capitalize(Text(card, "rarity")),
        ImageOf(card));

    private static string? ImageOf(JsonElement card)
    {
        if (card.TryGetProperty("image_uris", out var images))
        {
            return NullIfEmpty(Text(images, "normal"));
        }

        if (card.TryGetProperty("card_faces", out var faces) && faces.ValueKind == JsonValueKind.Array)
        {
            foreach (var face in faces.EnumerateArray())
            {
                if (face.TryGetProperty("image_uris", out var faceImages))
                {
                    return NullIfEmpty(Text(faceImages, "normal"));
                }
            }
        }

        return null;
    }

    private static string Capitalize(string value) =>
        value.Length == 0 ? value : char.ToUpper(value[0], CultureInfo.InvariantCulture) + value[1..];

    private static string Text(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(property, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;
}
