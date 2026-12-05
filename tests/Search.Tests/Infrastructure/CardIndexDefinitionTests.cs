using System.Text.Json;
using System.Text.Json.Nodes;
using Search.Infrastructure.OpenSearch;

namespace Search.Tests.Infrastructure;

public class CardIndexDefinitionTests
{
    private static JsonObject Properties => CardIndexDefinition.Body()["mappings"]!["properties"]!.AsObject();

    [Fact]
    public void Body_NomeEColecao_CopiadosParaOCampoDeBusca()
    {
        // "charizard obsidian" precisa casar com nome + coleção ao mesmo tempo.
        Assert.Equal(CardIndexDefinition.SearchTextField, Properties["name"]!["copy_to"]!.GetValue<string>());
        Assert.Equal(CardIndexDefinition.SearchTextField, Properties["setName"]!["copy_to"]!.GetValue<string>());
        var searchText = Properties[CardIndexDefinition.SearchTextField]!;
        Assert.Equal("text", searchText["type"]!.GetValue<string>());
        Assert.Equal("folded", searchText["analyzer"]!.GetValue<string>());
    }

    [Fact]
    public void Body_Ofertas_SaoNested()
    {
        Assert.Equal("nested", Properties["offers"]!["type"]!.GetValue<string>());
    }

    [Fact]
    public void Body_MapeiaTodosOsCamposDoDocumento()
    {
        // dynamic: strict recusa campo não mapeado; o documento serializado não pode ter campo a mais.
        var document = Search.Domain.Documents.CardDocument.Build(Search.Tests.Domain.CatalogCardTests.Charizard(), [Search.Tests.Domain.OfferTests.Create()], DateTimeOffset.UnixEpoch);
        var json = JsonSerializer.SerializeToNode(document, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.AsObject();

        Assert.All(json, field => Assert.True(Properties.ContainsKey(field.Key), $"Campo {field.Key} sem mapeamento."));
        var offerProperties = Properties["offers"]!["properties"]!.AsObject();
        Assert.All(json["offers"]![0]!.AsObject(), field => Assert.True(offerProperties.ContainsKey(field.Key), $"Campo offers.{field.Key} sem mapeamento."));
    }

    [Fact]
    public void Body_NaoCriaOAlias_QueETrocadoSoDepoisDoIndiceCriado()
    {
        Assert.Null(CardIndexDefinition.Body()["aliases"]);
        Assert.NotEqual(CardIndexDefinition.Alias, CardIndexDefinition.IndexName);
    }
}
