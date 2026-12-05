using Search.Domain;
using Search.Domain.Offers;

namespace Search.Tests.Domain;

public class OfferTests
{
    internal static readonly Guid ShopA = Guid.CreateVersion7();
    internal static readonly Guid ShopB = Guid.CreateVersion7();

    internal static Offer Create(
        Guid? listingId = null,
        Guid? cardId = null,
        Guid? shopId = null,
        string condition = "NM",
        string language = "PT",
        bool isFoil = false,
        decimal price = 10m,
        int quantity = 1,
        int revision = 1) =>
        Offer.Create(
            listingId ?? Guid.CreateVersion7(),
            cardId ?? CatalogCardTests.CardId,
            shopId ?? ShopA,
            condition,
            language,
            isFoil,
            null,
            price,
            quantity,
            revision,
            CatalogCardTests.Now).Value;

    [Fact]
    public void Create_DadosValidos_NormalizaSiglas()
    {
        var offer = Offer.Create(Guid.CreateVersion7(), CatalogCardTests.CardId, ShopA, " lp ", " en ", true, " Unlimited ", 15.5m, 2, 3, CatalogCardTests.Now);

        Assert.True(offer.IsSuccess);
        Assert.Equal("LP", offer.Value.Condition);
        Assert.Equal("EN", offer.Value.Language);
        Assert.True(offer.Value.IsFoil);
        Assert.Equal("Unlimited", offer.Value.Edition);
        Assert.Equal(15.5m, offer.Value.Price);
        Assert.Equal(2, offer.Value.Quantity);
        Assert.Equal(3, offer.Value.Revision);
    }

    [Theory]
    [InlineData("listing")]
    [InlineData("card")]
    [InlineData("shop")]
    [InlineData("condition")]
    [InlineData("language")]
    [InlineData("price")]
    [InlineData("quantity")]
    [InlineData("revision")]
    public void Create_CampoInvalido_RetornaErro(string invalid)
    {
        var offer = Offer.Create(
            invalid == "listing" ? Guid.Empty : Guid.CreateVersion7(),
            invalid == "card" ? Guid.Empty : CatalogCardTests.CardId,
            invalid == "shop" ? Guid.Empty : ShopA,
            invalid == "condition" ? " " : "NM",
            invalid == "language" ? "" : "PT",
            false,
            null,
            invalid == "price" ? 0m : 10m,
            invalid == "quantity" ? -1 : 1,
            invalid == "revision" ? 0 : 1,
            CatalogCardTests.Now);

        Assert.Equal(SearchErrors.InvalidOffer, offer.Error);
    }

    [Fact]
    public void ApplyIfNewer_RevisaoMaior_TrocaOEstado()
    {
        var offer = Create(price: 10m, quantity: 1, revision: 1);
        var newer = Create(listingId: offer.ListingId, condition: "LP", price: 8m, quantity: 0, revision: 2);

        var applied = offer.ApplyIfNewer(newer);

        Assert.True(applied);
        Assert.Equal("LP", offer.Condition);
        Assert.Equal(8m, offer.Price);
        Assert.Equal(0, offer.Quantity);
        Assert.Equal(2, offer.Revision);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ApplyIfNewer_RevisaoIgualOuMenor_IgnoraEventoVelho(int incomingRevision)
    {
        var offer = Create(price: 10m, revision: 2);
        var older = Create(listingId: offer.ListingId, price: 99m, revision: incomingRevision);

        var applied = offer.ApplyIfNewer(older);

        Assert.False(applied);
        Assert.Equal(10m, offer.Price);
        Assert.Equal(2, offer.Revision);
    }

    [Fact]
    public void ApplyIfNewer_OutraOferta_LancaExcecao()
    {
        var offer = Create();

        Assert.Throws<ArgumentException>(() => offer.ApplyIfNewer(Create(revision: 5)));
    }
}
