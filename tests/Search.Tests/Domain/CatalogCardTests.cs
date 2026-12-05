using Search.Domain;
using Search.Domain.Cards;

namespace Search.Tests.Domain;

public class CatalogCardTests
{
    internal static readonly DateTimeOffset Now = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
    internal static readonly Guid CardId = Guid.CreateVersion7();

    internal static CatalogCard Charizard(Guid? cardId = null) =>
        CatalogCard.Create(
            cardId ?? CardId,
            "Pokemon",
            "OBF",
            "Obsidian Flames",
            "125",
            "Charizard ex",
            "DoubleRare",
            "https://img.example/obf-125.png",
            Now).Value;

    [Fact]
    public void Create_DadosValidos_GuardaOsCamposSemEspacosNasPontas()
    {
        var card = CatalogCard.Create(CardId, " Pokemon ", " OBF ", " Obsidian Flames ", " 125 ", " Charizard ex ", " DoubleRare ", " ", Now);

        Assert.True(card.IsSuccess);
        Assert.Equal(CardId, card.Value.CardId);
        Assert.Equal("Pokemon", card.Value.Game);
        Assert.Equal("OBF", card.Value.SetCode);
        Assert.Equal("Obsidian Flames", card.Value.SetName);
        Assert.Equal("125", card.Value.CollectorNumber);
        Assert.Equal("Charizard ex", card.Value.Name);
        Assert.Equal("DoubleRare", card.Value.Rarity);
        Assert.Null(card.Value.ImageUrl);
        Assert.Equal(Now, card.Value.UpdatedAt);
    }

    [Theory]
    [InlineData(false, "Pokemon", "Charizard ex")]
    [InlineData(true, " ", "Charizard ex")]
    [InlineData(true, "Pokemon", "")]
    public void Create_SemIdJogoOuNome_RetornaErro(bool hasId, string game, string name)
    {
        var card = CatalogCard.Create(hasId ? CardId : Guid.Empty, game, "OBF", "Obsidian Flames", "125", name, "DoubleRare", null, Now);

        Assert.Equal(SearchErrors.InvalidCard, card.Error);
    }

    [Fact]
    public void Update_NovosDados_SobrescreveEAtualizaOHorario()
    {
        var card = Charizard();

        card.Update("Pokemon", "OBF", "Obsidian Flames", "125", "Charizard ex (alt)", "SpecialIllustrationRare", null, Now.AddDays(1));

        Assert.Equal("Charizard ex (alt)", card.Name);
        Assert.Equal("SpecialIllustrationRare", card.Rarity);
        Assert.Null(card.ImageUrl);
        Assert.Equal(Now.AddDays(1), card.UpdatedAt);
    }
}
