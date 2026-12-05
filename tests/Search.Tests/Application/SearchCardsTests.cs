using BuildingBlocks.Application;
using NSubstitute;
using Search.Application.Abstractions;
using Search.Application.UseCases.SearchCards;
using Search.Domain;

namespace Search.Tests.Application;

public class SearchCardsTests
{
    private readonly ICardIndex _index = Substitute.For<ICardIndex>();
    private readonly SearchCardsValidator _validator = new();

    [Fact]
    public async Task Handle_Filtros_NormalizaERepassaParaOIndice()
    {
        var expected = new PagedResult<CardSearchHit>([], 2, 10, 0);
        _index.SearchAsync(Arg.Any<CardSearchCriteria>(), Arg.Any<CancellationToken>()).Returns(expected);
        var query = new SearchCardsQuery(
            Q: "  charizard ",
            Game: " pokemon ",
            Set: " ",
            Rarity: null,
            Condition: "nm",
            Language: "pt",
            Foil: true,
            InStockOnly: true,
            MinPrice: 5m,
            MaxPrice: 50m,
            Sort: "-price",
            Page: 2,
            PageSize: 10);

        var result = await new SearchCardsHandler(_index).Handle(query, CancellationToken.None);

        Assert.Same(expected, result.Value);
        await _index.Received(1).SearchAsync(
            new CardSearchCriteria("charizard", "pokemon", null, null, "NM", "PT", true, true, 5m, 50m, CardSearchSort.PriceDesc, 2, 10),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(null, CardSearchSort.Relevance)]
    [InlineData("relevance", CardSearchSort.Relevance)]
    [InlineData("price", CardSearchSort.PriceAsc)]
    [InlineData("-price", CardSearchSort.PriceDesc)]
    [InlineData(" NAME ", CardSearchSort.Name)]
    public void TryParseSort_ValoresAceitos(string? value, CardSearchSort expected)
    {
        Assert.True(CardSearchSorts.TryParse(value, out var sort));
        Assert.Equal(expected, sort);
    }

    [Fact]
    public async Task Handle_OrdenacaoDesconhecida_RetornaErroSemConsultar()
    {
        var result = await new SearchCardsHandler(_index).Handle(new SearchCardsQuery(Sort: "barato"), CancellationToken.None);

        Assert.Equal(SearchErrors.InvalidSort, result.Error);
        await _index.DidNotReceive().SearchAsync(Arg.Any<CardSearchCriteria>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Criteria_FiltroDeOferta_IndicaQueAOfertaPrecisaCasar()
    {
        var plain = new CardSearchCriteria(null, null, null, null, null, null, null, false, null, null, CardSearchSort.Relevance, 1, 20);

        Assert.False(plain.HasOfferFilter);
        Assert.True((plain with { Condition = "NM" }).HasOfferFilter);
        Assert.True((plain with { Language = "PT" }).HasOfferFilter);
        Assert.True((plain with { Foil = false }).HasOfferFilter);
        Assert.True((plain with { MinPrice = 1m }).HasOfferFilter);
        Assert.True((plain with { MaxPrice = 1m }).HasOfferFilter);
        Assert.False((plain with { InStockOnly = true }).HasOfferFilter);
    }

    [Fact]
    public void Validator_PadraoSemFiltros_Valido()
    {
        Assert.True(_validator.Validate(new SearchCardsQuery()).IsValid);
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    [InlineData(101, 100)]
    public void Validator_PaginaForaDaJanela_Invalido(int page, int pageSize)
    {
        // O OpenSearch só pagina até 10.000 resultados (index.max_result_window).
        var result = _validator.Validate(new SearchCardsQuery(Page: page, PageSize: pageSize));

        Assert.False(result.IsValid);
    }

    [Fact]
    public void Validator_PaginaNoLimiteDaJanela_Valido()
    {
        Assert.True(_validator.Validate(new SearchCardsQuery(Page: 100, PageSize: 100)).IsValid);
    }

    [Theory]
    [InlineData("XX", null)]
    [InlineData(null, "PTB")]
    public void Validator_CondicaoOuIdiomaInvalido_Invalido(string? condition, string? language)
    {
        Assert.False(_validator.Validate(new SearchCardsQuery(Condition: condition, Language: language)).IsValid);
    }

    [Fact]
    public void Validator_PrecoMinimoMaiorQueMaximo_Invalido()
    {
        var result = _validator.Validate(new SearchCardsQuery(MinPrice: 50m, MaxPrice: 10m));

        Assert.Contains(result.Errors, error => error.ErrorMessage == SearchErrors.InvalidPriceRange.Message);
    }

    [Fact]
    public void Validator_PrecoNegativo_Invalido()
    {
        Assert.False(_validator.Validate(new SearchCardsQuery(MinPrice: -1m)).IsValid);
    }

    [Fact]
    public void Validator_TextoMuitoLongo_Invalido()
    {
        Assert.False(_validator.Validate(new SearchCardsQuery(Q: new string('a', SearchCardsQuery.MaxTextLength + 1))).IsValid);
    }

    [Fact]
    public void Validator_OrdenacaoDesconhecida_Invalido()
    {
        var result = _validator.Validate(new SearchCardsQuery(Sort: "barato"));

        Assert.Contains(result.Errors, error => error.ErrorMessage == SearchErrors.InvalidSort.Message);
    }
}
