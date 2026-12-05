using BuildingBlocks.SharedKernel;
using Inventory.Domain.Listings;

namespace Inventory.Tests.Domain;

public class ListingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid ShopId = Guid.CreateVersion7();
    private static readonly Guid CardId = Guid.CreateVersion7();

    internal static Result<Listing> Create(
        Guid? shopId = null,
        Guid? cardId = null,
        CardCondition condition = CardCondition.NearMint,
        string language = " pt ",
        bool isFoil = true,
        string? edition = " 1ª edição ",
        Money? price = null,
        int quantity = 3) =>
        Listing.Create(
            shopId ?? ShopId,
            cardId ?? CardId,
            condition,
            language,
            isFoil,
            edition,
            price ?? Money.Brl(12.5m),
            quantity,
            Now);

    [Fact]
    public void Create_DadosValidos_NormalizaELevantaListingCreated()
    {
        var listing = Create().Value;

        Assert.NotEqual(Guid.Empty, listing.Id.Value);
        Assert.Equal(ShopId, listing.ShopId);
        Assert.Equal(CardId, listing.CardId);
        Assert.Equal(CardCondition.NearMint, listing.Condition);
        Assert.Equal("PT", listing.Language);
        Assert.True(listing.IsFoil);
        Assert.Equal("1ª edição", listing.Edition);
        Assert.Equal(Money.Brl(12.5m), listing.Price);
        Assert.Equal(3, listing.Quantity);
        Assert.Equal(Now, listing.CreatedAt);
        Assert.Equal(Now, listing.UpdatedAt);

        var created = Assert.IsType<ListingCreated>(Assert.Single(listing.DomainEvents));
        Assert.Equal(listing.Id, created.ListingId);
        Assert.Equal(Money.Brl(12.5m), created.Price);
        Assert.Equal(3, created.Quantity);
    }

    [Fact]
    public void Create_SemLoja_RetornaErro()
    {
        Assert.Equal(ListingErrors.ShopRequired, Create(shopId: Guid.Empty).Error);
    }

    [Fact]
    public void Create_SemCard_RetornaErro()
    {
        Assert.Equal(ListingErrors.CardRequired, Create(cardId: Guid.Empty).Error);
    }

    [Fact]
    public void Create_CondicaoForaDaLista_RetornaErro()
    {
        Assert.Equal(ListingErrors.InvalidCondition, Create(condition: (CardCondition)99).Error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("xx")]
    [InlineData("português")]
    public void Create_IdiomaInvalido_RetornaErro(string language)
    {
        Assert.Equal(ListingErrors.InvalidLanguage, Create(language: language).Error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_EdicaoEmBranco_FicaSemEdicao(string? edition)
    {
        Assert.Null(Create(edition: edition).Value.Edition);
    }

    [Fact]
    public void Create_EdicaoNoLimite_Aceita()
    {
        var edition = new string('e', Listing.MaxEditionLength);

        Assert.Equal(edition, Create(edition: $"  {edition}  ").Value.Edition);
    }

    [Fact]
    public void Create_EdicaoAcimaDoLimite_RetornaErro()
    {
        Assert.Equal(ListingErrors.EditionTooLong, Create(edition: new string('e', Listing.MaxEditionLength + 1)).Error);
    }

    [Fact]
    public void Create_PrecoZero_RetornaErro()
    {
        Assert.Equal(ListingErrors.PriceMustBePositive, Create(price: Money.Brl(0m)).Error);
    }

    [Fact]
    public void Create_PrecoEmOutraMoeda_RetornaErro()
    {
        Assert.Equal(ListingErrors.UnsupportedCurrency, Create(price: Money.Create(10m, "USD").Value).Error);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(Listing.MaxQuantity + 1)]
    public void Create_QuantidadeForaDoIntervalo_RetornaErro(int quantity)
    {
        Assert.Equal(ListingErrors.InvalidInitialQuantity, Create(quantity: quantity).Error);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(Listing.MaxQuantity)]
    public void Create_QuantidadeNosLimites_Aceita(int quantity)
    {
        Assert.Equal(quantity, Create(quantity: quantity).Value.Quantity);
    }

    [Fact]
    public void ChangePrice_ValorNovo_AtualizaELevantaListingPriceChanged()
    {
        var listing = CreateWithoutEvents();
        var later = Now.AddHours(1);

        var result = listing.ChangePrice(Money.Brl(15m), later);

        Assert.True(result.IsSuccess);
        Assert.Equal(Money.Brl(15m), listing.Price);
        Assert.Equal(later, listing.UpdatedAt);
        var changed = Assert.IsType<ListingPriceChanged>(Assert.Single(listing.DomainEvents));
        Assert.Equal(Money.Brl(12.5m), changed.OldPrice);
        Assert.Equal(Money.Brl(15m), changed.NewPrice);
    }

    [Fact]
    public void ChangePrice_MesmoValor_NaoMudaNada()
    {
        var listing = CreateWithoutEvents();

        Assert.True(listing.ChangePrice(Money.Brl(12.5m), Now.AddHours(1)).IsSuccess);

        Assert.Empty(listing.DomainEvents);
        Assert.Equal(Now, listing.UpdatedAt);
    }

    [Fact]
    public void ChangePrice_Invalido_RetornaErroSemMudar()
    {
        var listing = CreateWithoutEvents();

        Assert.Equal(ListingErrors.PriceMustBePositive, listing.ChangePrice(Money.Brl(0m), Now).Error);
        Assert.Equal(ListingErrors.UnsupportedCurrency, listing.ChangePrice(Money.Create(10m, "USD").Value, Now).Error);

        Assert.Equal(Money.Brl(12.5m), listing.Price);
        Assert.Empty(listing.DomainEvents);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(Listing.MaxQuantity)]
    public void ChangeQuantity_DentroDoIntervalo_AtualizaELevantaListingStockChanged(int quantity)
    {
        var listing = CreateWithoutEvents();
        var later = Now.AddHours(1);

        var result = listing.ChangeQuantity(quantity, later);

        Assert.True(result.IsSuccess);
        Assert.Equal(quantity, listing.Quantity);
        Assert.Equal(later, listing.UpdatedAt);
        var changed = Assert.IsType<ListingStockChanged>(Assert.Single(listing.DomainEvents));
        Assert.Equal(3, changed.OldQuantity);
        Assert.Equal(quantity, changed.NewQuantity);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(Listing.MaxQuantity + 1)]
    public void ChangeQuantity_ForaDoIntervalo_RetornaErroSemMudar(int quantity)
    {
        var listing = CreateWithoutEvents();

        Assert.Equal(ListingErrors.InvalidQuantity, listing.ChangeQuantity(quantity, Now).Error);

        Assert.Equal(3, listing.Quantity);
        Assert.Empty(listing.DomainEvents);
    }

    [Fact]
    public void ChangeQuantity_MesmaQuantidade_NaoMudaNada()
    {
        var listing = CreateWithoutEvents();

        Assert.True(listing.ChangeQuantity(3, Now.AddHours(1)).IsSuccess);

        Assert.Empty(listing.DomainEvents);
        Assert.Equal(Now, listing.UpdatedAt);
    }

    [Fact]
    public void Create_OfertaNova_NasceNaRevisaoUm()
    {
        Assert.Equal(1, Create().Value.Revision);
    }

    [Fact]
    public void ChangePrice_PrecoNovo_AvancaARevisao()
    {
        var listing = CreateWithoutEvents();

        listing.ChangePrice(Money.Brl(20m), Now.AddHours(1));
        listing.ChangePrice(Money.Brl(21m), Now.AddHours(2));

        Assert.Equal(3, listing.Revision);
    }

    [Fact]
    public void ChangePrice_MesmoPreco_MantemARevisao()
    {
        var listing = CreateWithoutEvents();

        listing.ChangePrice(listing.Price, Now.AddHours(1));

        Assert.Equal(1, listing.Revision);
    }

    [Fact]
    public void ChangePrice_PrecoInvalido_MantemARevisao()
    {
        var listing = CreateWithoutEvents();

        listing.ChangePrice(Money.Brl(0m), Now.AddHours(1));

        Assert.Equal(1, listing.Revision);
    }

    [Fact]
    public void ChangeQuantity_QuantidadeNova_AvancaARevisao()
    {
        var listing = CreateWithoutEvents();

        listing.ChangeQuantity(0, Now.AddHours(1));

        Assert.Equal(2, listing.Revision);
    }

    [Fact]
    public void ChangeQuantity_MesmaQuantidade_MantemARevisao()
    {
        var listing = CreateWithoutEvents();

        listing.ChangeQuantity(listing.Quantity, Now.AddHours(1));

        Assert.Equal(1, listing.Revision);
    }

    private static Listing CreateWithoutEvents()
    {
        var listing = Create().Value;
        listing.ClearDomainEvents();
        return listing;
    }
}
