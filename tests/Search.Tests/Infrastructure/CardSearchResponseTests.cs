using System.Text.Json;
using Search.Infrastructure.OpenSearch;

namespace Search.Tests.Infrastructure;

public class CardSearchResponseTests
{
    private static readonly Guid CardId = Guid.CreateVersion7();

    private static string Hit(string? minPrice, string innerHits = "") => $$"""
        {
          "_id": "{{CardId}}",
          "_source": {
            "cardId": "{{CardId}}", "name": "Charizard ex", "game": "Pokemon", "setCode": "OBF",
            "setName": "Obsidian Flames", "collectorNumber": "125", "rarity": "DoubleRare",
            "imageUrl": null, "minPrice": {{minPrice ?? "null"}}, "shopCount": 2, "offerCount": 3,
            "conditions": ["NM", "LP"], "languages": ["EN", "PT"], "hasFoil": true
          }
          {{innerHits}}
        }
        """;

    private static JsonDocument Response(int total, params string[] hits) =>
        JsonDocument.Parse($$"""{ "hits": { "total": { "value": {{total}}, "relation": "eq" }, "hits": [{{string.Join(",", hits)}}] } }""");

    [Fact]
    public void Parse_Resultado_LeOsCamposDoCardEOTotal()
    {
        using var json = Response(41, Hit("9.9"));

        var page = CardSearchResponse.Parse(json, page: 3, pageSize: 20);

        Assert.Equal(41, page.TotalCount);
        Assert.Equal(3, page.Page);
        Assert.Equal(20, page.PageSize);
        var hit = Assert.Single(page.Items);
        Assert.Equal(CardId, hit.CardId);
        Assert.Equal("Charizard ex", hit.Name);
        Assert.Equal("Pokemon", hit.Game);
        Assert.Equal("OBF", hit.SetCode);
        Assert.Equal("Obsidian Flames", hit.SetName);
        Assert.Equal("125", hit.CollectorNumber);
        Assert.Equal("DoubleRare", hit.Rarity);
        Assert.Null(hit.ImageUrl);
        Assert.Equal(9.9m, hit.FromPrice);
        Assert.Equal(2, hit.ShopCount);
        Assert.Equal(3, hit.OfferCount);
        Assert.Equal(["NM", "LP"], hit.Conditions);
        Assert.Equal(["EN", "PT"], hit.Languages);
        Assert.True(hit.HasFoil);
    }

    [Fact]
    public void Parse_ComOfertaQueCasou_UsaOPrecoDelaNoLugarDoMenorPrecoDoCard()
    {
        const string innerHits = """
            , "inner_hits": { "offers": { "hits": { "total": { "value": 2 }, "hits": [ { "_source": { "price": 15.5, "condition": "NM" } } ] } } }
            """;
        using var json = Response(1, Hit("9.9", innerHits));

        var hit = CardSearchResponse.Parse(json, 1, 20).Items[0];

        Assert.Equal(15.5m, hit.FromPrice);
    }

    [Fact]
    public void Parse_CardSemOferta_PrecoNulo()
    {
        using var json = Response(1, Hit(null));

        Assert.Null(CardSearchResponse.Parse(json, 1, 20).Items[0].FromPrice);
    }

    [Fact]
    public void Parse_SemResultados_PaginaVazia()
    {
        using var json = Response(0);

        var page = CardSearchResponse.Parse(json, 1, 20);

        Assert.Empty(page.Items);
        Assert.Equal(0, page.TotalCount);
    }
}
