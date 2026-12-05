using System.Text.Json;
using BuildingBlocks.Application;
using Search.Application.UseCases.SearchCards;

namespace Search.Infrastructure.OpenSearch;

/// <summary>Lê a resposta do <c>_search</c> e devolve a página de resultados.</summary>
public static class CardSearchResponse
{
    public static PagedResult<CardSearchHit> Parse(JsonDocument response, int page, int pageSize)
    {
        ArgumentNullException.ThrowIfNull(response);

        var hits = response.RootElement.GetProperty("hits");
        var total = hits.GetProperty("total").GetProperty("value").GetInt32();
        var items = hits.GetProperty("hits").EnumerateArray().Select(ReadHit).ToList();
        return new PagedResult<CardSearchHit>(items, page, pageSize, total);
    }

    private static CardSearchHit ReadHit(JsonElement hit)
    {
        var source = hit.GetProperty("_source");
        return new CardSearchHit(
            source.GetProperty("cardId").GetGuid(),
            Text(source, "name"),
            Text(source, "game"),
            Text(source, "setCode"),
            Text(source, "setName"),
            Text(source, "collectorNumber"),
            Text(source, "rarity"),
            OptionalText(source, "imageUrl"),
            MatchedOfferPrice(hit) ?? OptionalDecimal(source, "minPrice"),
            source.GetProperty("shopCount").GetInt32(),
            source.GetProperty("offerCount").GetInt32(),
            Strings(source, "conditions"),
            Strings(source, "languages"),
            source.GetProperty("hasFoil").GetBoolean());
    }

    // Com filtro de oferta, o inner_hits traz a oferta mais barata entre as que casaram.
    private static decimal? MatchedOfferPrice(JsonElement hit) =>
        hit.TryGetProperty("inner_hits", out var inner)
        && inner.TryGetProperty("offers", out var offers)
        && offers.GetProperty("hits").GetProperty("hits") is { ValueKind: JsonValueKind.Array } offerHits
        && offerHits.GetArrayLength() > 0
            ? offerHits[0].GetProperty("_source").GetProperty("price").GetDecimal()
            : null;

    private static string Text(JsonElement source, string name) =>
        source.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : string.Empty;

    private static string? OptionalText(JsonElement source, string name) =>
        source.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static decimal? OptionalDecimal(JsonElement source, string name) =>
        source.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDecimal() : null;

    private static List<string> Strings(JsonElement source, string name) =>
        source.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Select(item => item.GetString()!).ToList()
            : [];
}
