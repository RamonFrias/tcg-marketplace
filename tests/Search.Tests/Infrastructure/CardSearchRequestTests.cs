using System.Text.Json.Nodes;
using Search.Application.UseCases.SearchCards;
using Search.Infrastructure.OpenSearch;

namespace Search.Tests.Infrastructure;

public class CardSearchRequestTests
{
    private static readonly CardSearchCriteria NoFilters =
        new(null, null, null, null, null, null, null, false, null, null, CardSearchSort.Relevance, 1, 20);

    private static JsonArray Filters(JsonObject request) => request["query"]!["bool"]!["filter"]!.AsArray();

    private static JsonObject? Nested(JsonObject request) =>
        Filters(request).Select(filter => filter!["nested"]).OfType<JsonObject>().SingleOrDefault();

    [Fact]
    public void Build_SemFiltros_PrimeiraPaginaSemTextoNemFiltros()
    {
        var request = CardSearchRequest.Build(NoFilters);

        Assert.Equal(0, request["from"]!.GetValue<int>());
        Assert.Equal(20, request["size"]!.GetValue<int>());
        Assert.True(request["track_total_hits"]!.GetValue<bool>());
        Assert.Null(request["query"]!["bool"]!["must"]);
        Assert.Empty(Filters(request));
        Assert.DoesNotContain("offers", request["_source"]!.AsArray().Select(field => field!.GetValue<string>()));
    }

    [Fact]
    public void Build_Pagina3De10_ComecaNoResultado20()
    {
        var request = CardSearchRequest.Build(NoFilters with { Page = 3, PageSize = 10 });

        Assert.Equal(20, request["from"]!.GetValue<int>());
        Assert.Equal(10, request["size"]!.GetValue<int>());
    }

    [Fact]
    public void Build_Texto_BuscaNomeEColecaoJuntosComToleranciaEPrefixo()
    {
        var request = CardSearchRequest.Build(NoFilters with { Text = "charizrd obsidian" });

        var should = request["query"]!["bool"]!["must"]![0]!["bool"]!["should"]!.AsArray();
        var fuzzy = should.Select(clause => clause!["match"]?[CardIndexDefinition.SearchTextField]).OfType<JsonObject>().Single();
        Assert.Equal("charizrd obsidian", fuzzy["query"]!.GetValue<string>());
        Assert.Equal("AUTO", fuzzy["fuzziness"]!.GetValue<string>());
        Assert.Equal("and", fuzzy["operator"]!.GetValue<string>());
        var prefix = should.Select(clause => clause!["match_bool_prefix"]?[CardIndexDefinition.SearchTextField]).OfType<JsonObject>().Single();
        Assert.Equal("and", prefix["operator"]!.GetValue<string>());
        Assert.Contains(should, clause => clause!["term"]?["setCode"] is not null);
    }

    [Fact]
    public void Build_Texto_NomeCasandoPesaMaisNaRelevancia()
    {
        var request = CardSearchRequest.Build(NoFilters with { Text = "charizard" });

        var boost = request["query"]!["bool"]!["should"]![0]!["match"]!["name"]!;
        Assert.Equal("charizard", boost["query"]!.GetValue<string>());
        Assert.Equal(3, boost["boost"]!.GetValue<int>());
    }

    [Fact]
    public void Build_FiltrosDoCard_ViramTermosNoCard()
    {
        var request = CardSearchRequest.Build(NoFilters with { Game = "pokemon", SetCode = "OBF", Rarity = "DoubleRare", InStockOnly = true });

        var filters = Filters(request).Select(filter => filter!.ToJsonString()).ToList();
        Assert.Contains("""{"term":{"game":"pokemon"}}""", filters);
        Assert.Contains("""{"term":{"setCode":"OBF"}}""", filters);
        Assert.Contains("""{"term":{"rarity":"DoubleRare"}}""", filters);
        Assert.Contains("""{"term":{"inStock":true}}""", filters);
        Assert.Null(Nested(request));
    }

    [Fact]
    public void Build_FiltrosDeOferta_CasamNaMesmaOfertaETrazemAMaisBarata()
    {
        var request = CardSearchRequest.Build(NoFilters with { Condition = "NM", Language = "PT", Foil = false, MinPrice = 5m, MaxPrice = 50m });

        var nested = Nested(request)!;
        Assert.Equal("offers", nested["path"]!.GetValue<string>());
        var offerFilters = nested["query"]!["bool"]!["filter"]!.AsArray().Select(filter => filter!.ToJsonString()).ToList();
        Assert.Contains("""{"term":{"offers.condition":"NM"}}""", offerFilters);
        Assert.Contains("""{"term":{"offers.language":"PT"}}""", offerFilters);
        Assert.Contains("""{"term":{"offers.isFoil":false}}""", offerFilters);
        Assert.Contains("""{"range":{"offers.price":{"gte":5,"lte":50}}}""", offerFilters);
        Assert.Equal(1, nested["inner_hits"]!["size"]!.GetValue<int>());
        Assert.Equal("asc", nested["inner_hits"]!["sort"]![0]!["offers.price"]!["order"]!.GetValue<string>());
    }

    [Fact]
    public void Build_SoPrecoMinimo_RangeSemTeto()
    {
        var request = CardSearchRequest.Build(NoFilters with { MinPrice = 5m });

        var range = Nested(request)!["query"]!["bool"]!["filter"]![0]!.ToJsonString();
        Assert.Equal("""{"range":{"offers.price":{"gte":5}}}""", range);
    }

    [Fact]
    public void Build_PrecoSemFiltroDeOferta_OrdenaPeloMenorPrecoDoCard()
    {
        var request = CardSearchRequest.Build(NoFilters with { Sort = CardSearchSort.PriceDesc });

        var first = request["sort"]![0]!["minPrice"]!;
        Assert.Equal("desc", first["order"]!.GetValue<string>());
        Assert.Equal("_last", first["missing"]!.GetValue<string>());
    }

    [Fact]
    public void Build_PrecoComFiltroDeOferta_OrdenaPelaOfertaMaisBarataQueCasa()
    {
        var request = CardSearchRequest.Build(NoFilters with { Condition = "NM", Sort = CardSearchSort.PriceAsc });

        var first = request["sort"]![0]!["offers.price"]!;
        Assert.Equal("asc", first["order"]!.GetValue<string>());
        Assert.Equal("min", first["mode"]!.GetValue<string>());
        Assert.Equal("offers", first["nested"]!["path"]!.GetValue<string>());
        Assert.Equal(
            """{"bool":{"filter":[{"term":{"offers.condition":"NM"}}]}}""",
            first["nested"]!["filter"]!.ToJsonString());
    }

    [Theory]
    [InlineData(CardSearchSort.Relevance, true, "_score")]
    [InlineData(CardSearchSort.Relevance, false, "name.sort")]
    [InlineData(CardSearchSort.Name, true, "name.sort")]
    public void Build_Ordenacao_PrimeiroCriterio(CardSearchSort sort, bool withText, string expectedField)
    {
        var request = CardSearchRequest.Build(NoFilters with { Sort = sort, Text = withText ? "charizard" : null });

        var first = request["sort"]![0]!;
        var field = first is JsonValue value ? value.GetValue<string>() : first.AsObject().Single().Key;
        Assert.Equal(expectedField, field);
    }

    [Fact]
    public void Build_QualquerOrdenacao_DesempataPeloIdParaAPaginacaoSerEstavel()
    {
        var request = CardSearchRequest.Build(NoFilters with { Sort = CardSearchSort.PriceAsc });

        Assert.Equal("cardId", request["sort"]!.AsArray()[^1]!.AsObject().Single().Key);
    }
}
