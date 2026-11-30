using BuildingBlocks.Application;
using NSubstitute;
using Store.Application.Abstractions;
using Store.Application.UseCases.Shops;
using Store.Application.UseCases.Shops.GetShop;
using Store.Application.UseCases.Shops.ListShops;
using Store.Domain.Shops;

namespace Store.Tests.Application;

public class QueryHandlerTests
{
    private readonly IShopReadService _reads = Substitute.For<IShopReadService>();

    private static ShopResponse Response(Guid id, string slug = "toca-do-dragao") =>
        new(id, "Toca do Dragão", slug, "Campinas", "SP", null, DateTimeOffset.UnixEpoch);

    [Fact]
    public async Task GetShop_Existente_RetornaALoja()
    {
        var id = Guid.NewGuid();
        _reads.GetByIdAsync(id, Arg.Any<CancellationToken>()).Returns(Response(id));

        var result = await new GetShopHandler(_reads).Handle(new GetShopQuery(id), CancellationToken.None);

        Assert.Equal(id, result.Value.Id);
    }

    [Fact]
    public async Task GetShop_Inexistente_RetornaNotFound()
    {
        _reads.GetByIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((ShopResponse?)null);

        var result = await new GetShopHandler(_reads).Handle(new GetShopQuery(Guid.NewGuid()), CancellationToken.None);

        Assert.Equal(ShopErrors.NotFound, result.Error);
    }

    [Fact]
    public async Task GetShopBySlug_NormalizaOSlugAntesDeBuscar()
    {
        var id = Guid.NewGuid();
        _reads.GetBySlugAsync("toca-do-dragao", Arg.Any<CancellationToken>()).Returns(Response(id));

        var result = await new GetShopBySlugHandler(_reads)
            .Handle(new GetShopBySlugQuery(" Toca-Do-Dragao "), CancellationToken.None);

        Assert.Equal(id, result.Value.Id);
    }

    [Fact]
    public async Task GetShopBySlug_Inexistente_RetornaNotFound()
    {
        _reads.GetBySlugAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((ShopResponse?)null);

        var result = await new GetShopBySlugHandler(_reads)
            .Handle(new GetShopBySlugQuery("nao-existe"), CancellationToken.None);

        Assert.Equal(ShopErrors.NotFound, result.Error);
    }

    [Fact]
    public async Task ListShops_RepassaOFiltroNormalizado()
    {
        var page = new PagedResult<ShopResponse>([Response(Guid.NewGuid())], 2, 10, 11);
        _reads.ListAsync(Arg.Any<ShopFilter>(), Arg.Any<CancellationToken>()).Returns(page);

        var result = await new ListShopsHandler(_reads)
            .Handle(new ListShopsQuery(" sp ", " Campinas ", " toca ", 2, 10), CancellationToken.None);

        Assert.Same(page, result.Value);
        await _reads.Received(1).ListAsync(new ShopFilter("SP", "Campinas", "toca", 2, 10), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ListShops_FiltrosVazios_ViramNulos()
    {
        _reads.ListAsync(Arg.Any<ShopFilter>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ShopResponse>([], 1, 20, 0));

        await new ListShopsHandler(_reads).Handle(new ListShopsQuery(" ", "", null, 1, 20), CancellationToken.None);

        await _reads.Received(1).ListAsync(new ShopFilter(null, null, null, 1, 20), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ListShops_EstadoInvalido_RetornaErroSemConsultar()
    {
        var result = await new ListShopsHandler(_reads)
            .Handle(new ListShopsQuery("XX", null, null, 1, 20), CancellationToken.None);

        Assert.Equal(ShopErrors.InvalidState, result.Error);
        await _reads.DidNotReceive().ListAsync(Arg.Any<ShopFilter>(), Arg.Any<CancellationToken>());
    }
}
