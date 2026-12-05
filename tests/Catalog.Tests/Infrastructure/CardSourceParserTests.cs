using System.Text.Json;
using Catalog.Infrastructure.Import;

namespace Catalog.Tests.Infrastructure;

public class CardSourceParserTests
{
    private static JsonElement Fixture(string name)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name)));
        return json.RootElement.Clone();
    }

    [Fact]
    public void Scryfall_CardComum_ViraCardCanonico()
    {
        var page = ScryfallParser.ParsePage(Fixture("scryfall-page.json"));

        var card = page.Cards[0];
        Assert.Equal(("dmu", "Dominaria United", "107"), (card.SetCode, card.SetName, card.CollectorNumber));
        Assert.Equal("Sheoldred, the Apocalypse", card.Name);
        Assert.Equal("Mythic", card.Rarity);
        Assert.Equal("https://cards.scryfall.io/normal/front/0/e/0e6c.jpg", card.ImageUrl);
    }

    [Fact]
    public void Scryfall_CardDeDuasFaces_UsaONomeCompletoEAImagemDaPrimeiraFace()
    {
        var card = ScryfallParser.ParsePage(Fixture("scryfall-page.json")).Cards[1];

        Assert.Equal("Delver of Secrets // Insectile Aberration", card.Name);
        Assert.Equal("https://cards.scryfall.io/normal/front/d/e/delver.jpg", card.ImageUrl);
        Assert.Equal("Common", card.Rarity);
    }

    [Fact]
    public void Scryfall_CardSemImagem_FicaSemUrlEComONumeroComoTexto()
    {
        var card = ScryfallParser.ParsePage(Fixture("scryfall-page.json")).Cards[2];

        Assert.Null(card.ImageUrl);
        Assert.Equal("300★", card.CollectorNumber);
        Assert.Equal("Special", card.Rarity);
    }

    [Fact]
    public void Scryfall_ComMaisPaginas_DevolveAProxima()
    {
        var page = ScryfallParser.ParsePage(Fixture("scryfall-page.json"));

        Assert.Equal(3, page.Cards.Count);
        Assert.Equal("https", page.NextPage?.Scheme);
        Assert.Contains("page=2", page.NextPage!.Query, StringComparison.Ordinal);
    }

    [Fact]
    public void Scryfall_UltimaPagina_SemProxima()
    {
        using var json = JsonDocument.Parse("""{ "has_more": false, "next_page": "https://x/y", "data": [] }""");

        var page = ScryfallParser.ParsePage(json.RootElement);

        Assert.Null(page.NextPage);
        Assert.Empty(page.Cards);
    }

    [Fact]
    public void PokemonTcg_Card_ViraCardCanonico()
    {
        var page = PokemonTcgParser.ParsePage(Fixture("pokemontcg-page.json"), page: 1, pageSize: 2);

        var card = page.Cards[0];
        Assert.Equal(("base1", "Base", "4"), (card.SetCode, card.SetName, card.CollectorNumber));
        Assert.Equal(("Charizard", "Rare Holo"), (card.Name, card.Rarity));
        Assert.Equal("https://images.pokemontcg.io/base1/4.png", card.ImageUrl);
    }

    [Fact]
    public void PokemonTcg_CardSemRaridadeNemImagem_FicaPromoSemUrl()
    {
        var card = PokemonTcgParser.ParsePage(Fixture("pokemontcg-page.json"), page: 1, pageSize: 2).Cards[1];

        Assert.Equal(PokemonTcgParser.MissingRarity, card.Rarity);
        Assert.Null(card.ImageUrl);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void PokemonTcg_HasMore_PeloTotalDeCards(int page, bool hasMore)
    {
        // totalCount 5 com páginas de 2: as páginas 1 e 2 têm mais depois; a 3 é a última.
        Assert.Equal(hasMore, PokemonTcgParser.ParsePage(Fixture("pokemontcg-page.json"), page, pageSize: 2).HasMore);
    }

    [Fact]
    public void PokemonTcg_PaginaVazia_NaoTemMais()
    {
        using var json = JsonDocument.Parse("""{ "data": [], "totalCount": 100 }""");

        Assert.False(PokemonTcgParser.ParsePage(json.RootElement, 1, 250).HasMore);
    }
}
