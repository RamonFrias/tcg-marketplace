using Search.Domain.Documents;
using static Search.Tests.Domain.OfferTests;

namespace Search.Tests.Domain;

public class CardDocumentTests
{
    private static readonly DateTimeOffset Later = CatalogCardTests.Now.AddMinutes(5);

    [Fact]
    public void Build_SemOfertas_CardAparecesSemEstoqueESemPreco()
    {
        var document = CardDocument.Build(CatalogCardTests.Charizard(), [], Later);

        Assert.Equal(CatalogCardTests.CardId, document.CardId);
        Assert.Equal("Charizard ex", document.Name);
        Assert.Equal("Pokemon", document.Game);
        Assert.Equal("OBF", document.SetCode);
        Assert.Equal("Obsidian Flames", document.SetName);
        Assert.Equal("125", document.CollectorNumber);
        Assert.Equal("DoubleRare", document.Rarity);
        Assert.Equal("https://img.example/obf-125.png", document.ImageUrl);
        Assert.False(document.InStock);
        Assert.Null(document.MinPrice);
        Assert.Equal(0, document.ShopCount);
        Assert.Equal(0, document.OfferCount);
        Assert.Equal(0, document.TotalQuantity);
        Assert.Empty(document.Offers);
        Assert.Equal(Later, document.UpdatedAt);
    }

    [Fact]
    public void Build_OfertasComEstoque_ResumeMenorPrecoLojasCondicoesEIdiomas()
    {
        var offers = new[]
        {
            Create(shopId: ShopA, condition: "LP", language: "EN", price: 12m, quantity: 2),
            Create(shopId: ShopA, condition: "NM", language: "PT", isFoil: true, price: 30m, quantity: 1),
            Create(shopId: ShopB, condition: "NM", language: "PT", price: 9.9m, quantity: 4),
        };

        var document = CardDocument.Build(CatalogCardTests.Charizard(), offers, Later);

        Assert.True(document.InStock);
        Assert.Equal(9.9m, document.MinPrice);
        Assert.Equal(2, document.ShopCount);
        Assert.Equal(3, document.OfferCount);
        Assert.Equal(7, document.TotalQuantity);
        Assert.Equal(["NM", "LP"], document.Conditions);
        Assert.Equal(["EN", "PT"], document.Languages);
        Assert.True(document.HasFoil);
    }

    [Fact]
    public void Build_OfertaEsgotada_FicaDeForaDoResumoEDasOfertas()
    {
        var offers = new[]
        {
            Create(condition: "NM", price: 5m, quantity: 0),
            Create(condition: "HP", price: 20m, quantity: 1),
        };

        var document = CardDocument.Build(CatalogCardTests.Charizard(), offers, Later);

        Assert.Equal(20m, document.MinPrice);
        Assert.Equal(1, document.OfferCount);
        Assert.Equal(["HP"], document.Conditions);
        Assert.Single(document.Offers);
    }

    [Fact]
    public void Build_SoOfertasEsgotadas_FicaSemEstoque()
    {
        var document = CardDocument.Build(CatalogCardTests.Charizard(), [Create(quantity: 0)], Later);

        Assert.False(document.InStock);
        Assert.Null(document.MinPrice);
    }

    [Fact]
    public void Build_OfertaDeOutroCard_FicaDeFora()
    {
        var document = CardDocument.Build(CatalogCardTests.Charizard(), [Create(cardId: Guid.CreateVersion7())], Later);

        Assert.Empty(document.Offers);
    }

    [Fact]
    public void Build_Condicoes_SeguemAOrdemDeConservacao()
    {
        var offers = new[] { Create(condition: "DMG"), Create(condition: "MP"), Create(condition: "NM"), Create(condition: "HP"), Create(condition: "LP") };

        var document = CardDocument.Build(CatalogCardTests.Charizard(), offers, Later);

        Assert.Equal(["NM", "LP", "MP", "HP", "DMG"], document.Conditions);
    }

    [Fact]
    public void Build_Ofertas_VemDaMaisBarataParaAMaisCaraComOsDadosDaVariante()
    {
        var expensive = Create(shopId: ShopA, condition: "LP", language: "EN", isFoil: true, price: 50m, quantity: 2);
        var cheap = Create(shopId: ShopB, price: 7m, quantity: 3);

        var document = CardDocument.Build(CatalogCardTests.Charizard(), [expensive, cheap], Later);

        Assert.Equal([7m, 50m], document.Offers.Select(offer => offer.Price));
        var last = document.Offers[1];
        Assert.Equal(expensive.ListingId, last.ListingId);
        Assert.Equal(ShopA, last.ShopId);
        Assert.Equal("LP", last.Condition);
        Assert.Equal("EN", last.Language);
        Assert.True(last.IsFoil);
        Assert.Equal(2, last.Quantity);
    }
}
