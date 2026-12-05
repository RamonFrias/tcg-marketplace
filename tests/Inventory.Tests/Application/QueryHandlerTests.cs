using BuildingBlocks.Application;
using Inventory.Application.Abstractions;
using Inventory.Application.UseCases.Listings;
using Inventory.Application.UseCases.Listings.GetListing;
using Inventory.Application.UseCases.Listings.ListListings;
using Inventory.Domain.Listings;
using NSubstitute;

namespace Inventory.Tests.Application;

public class QueryHandlerTests
{
    private readonly IListingReadService _reads = Substitute.For<IListingReadService>();

    [Fact]
    public async Task GetListing_Existente_DevolveAOferta()
    {
        var id = Guid.CreateVersion7();
        var response = Response(id);
        _reads.GetByIdAsync(id, Arg.Any<CancellationToken>()).Returns(response);

        var result = await new GetListingHandler(_reads).Handle(new GetListingQuery(id), CancellationToken.None);

        Assert.Same(response, result.Value);
    }

    [Fact]
    public async Task GetListing_Inexistente_RetornaNotFound()
    {
        var result = await new GetListingHandler(_reads).Handle(new GetListingQuery(Guid.CreateVersion7()), CancellationToken.None);

        Assert.Equal(ListingErrors.NotFound, result.Error);
    }

    [Fact]
    public async Task ListListings_FiltrosEmTexto_ViramFiltroNormalizado()
    {
        var cardId = Guid.CreateVersion7();
        var page = new PagedResult<ListingResponse>([], 2, 10, 0);
        _reads.ListAsync(Arg.Any<ListingFilter>(), Arg.Any<CancellationToken>()).Returns(page);

        var result = await new ListListingsHandler(_reads).Handle(
            new ListListingsQuery(cardId, null, " lp ", "en", true, true, 2, 10),
            CancellationToken.None);

        Assert.Same(page, result.Value);
        await _reads.Received(1).ListAsync(
            new ListingFilter(cardId, null, CardCondition.LightlyPlayed, "EN", true, true, 2, 10),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ListListings_SemFiltros_PassaNulos()
    {
        await new ListListingsHandler(_reads).Handle(new ListListingsQuery(null, null, " ", null, null), CancellationToken.None);

        await _reads.Received(1).ListAsync(
            new ListingFilter(null, null, null, null, null, false, 1, 20),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ListListings_CondicaoOuIdiomaInvalidos_RetornaErroSemConsultar()
    {
        var handler = new ListListingsHandler(_reads);

        Assert.Equal(
            ListingErrors.InvalidCondition,
            (await handler.Handle(new ListListingsQuery(null, null, "EX", null, null), CancellationToken.None)).Error);
        Assert.Equal(
            ListingErrors.InvalidLanguage,
            (await handler.Handle(new ListListingsQuery(null, null, null, "XX", null), CancellationToken.None)).Error);
        await _reads.DidNotReceive().ListAsync(Arg.Any<ListingFilter>(), Arg.Any<CancellationToken>());
    }

    private static ListingResponse Response(Guid id) => new(
        id,
        Guid.CreateVersion7(),
        "Toca do Dragão",
        "toca-do-dragao",
        Guid.CreateVersion7(),
        "Dragão de Cristal",
        "Magic",
        "dem1",
        "007",
        "NM",
        "PT",
        false,
        null,
        12.5m,
        "BRL",
        3,
        DateTimeOffset.UnixEpoch,
        DateTimeOffset.UnixEpoch);
}
