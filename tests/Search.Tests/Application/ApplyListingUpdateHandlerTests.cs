using BuildingBlocks.Application;
using NSubstitute;
using Search.Application.Abstractions;
using Search.Application.UseCases.Offers;
using Search.Domain;
using Search.Domain.Offers;
using Search.Tests.Domain;

namespace Search.Tests.Application;

public class ApplyListingUpdateHandlerTests
{
    private static readonly Guid ListingId = Guid.CreateVersion7();

    private readonly ISearchStore _store = Substitute.For<ISearchStore>();
    private readonly IReindexQueue _queue = Substitute.For<IReindexQueue>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly TimeProvider _clock = Substitute.For<TimeProvider>();
    private readonly ApplyListingUpdateHandler _handler;

    public ApplyListingUpdateHandlerTests()
    {
        _clock.GetUtcNow().Returns(CatalogCardTests.Now);
        _handler = new ApplyListingUpdateHandler(_store, _queue, _unitOfWork, _clock);
    }

    private static ApplyListingUpdateCommand Command(
        int revision = 1,
        decimal price = 10m,
        string currency = "BRL",
        Guid? cardId = null,
        int quantity = 2) =>
        new(ListingId, cardId ?? CatalogCardTests.CardId, OfferTests.ShopA, "NM", "PT", false, null, price, currency, quantity, revision);

    [Fact]
    public async Task Handle_OfertaNova_GuardaEPedeReindexacaoDoCard()
    {
        var result = await _handler.Handle(Command(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        _store.Received(1).AddOffer(Arg.Is<Offer>(offer => offer.ListingId == ListingId && offer.Revision == 1 && offer.Quantity == 2));
        Received.InOrder(() =>
        {
            _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>());
            _queue.RequestAsync(CatalogCardTests.CardId, Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task Handle_RevisaoMaior_AtualizaASalva()
    {
        var existing = OfferTests.Create(listingId: ListingId, price: 10m, revision: 1);
        _store.FindOfferAsync(ListingId, Arg.Any<CancellationToken>()).Returns(existing);

        await _handler.Handle(Command(revision: 2, price: 8m), CancellationToken.None);

        Assert.Equal(8m, existing.Price);
        _store.DidNotReceive().AddOffer(Arg.Any<Offer>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        await _queue.Received(1).RequestAsync(CatalogCardTests.CardId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_EventoVelho_NaoGravaMasPedeReindexacao()
    {
        // Se o processo caiu depois de gravar e antes de pedir a reindexação, a reentrega chega como "velha":
        // pedir de novo garante que o documento não fique para trás.
        var existing = OfferTests.Create(listingId: ListingId, price: 10m, revision: 3);
        _store.FindOfferAsync(ListingId, Arg.Any<CancellationToken>()).Returns(existing);

        var result = await _handler.Handle(Command(revision: 2, price: 99m), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(10m, existing.Price);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
        await _queue.Received(1).RequestAsync(CatalogCardTests.CardId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_OfertaMudouDeCard_ReindexaOsDoisCards()
    {
        var oldCard = Guid.CreateVersion7();
        var existing = OfferTests.Create(listingId: ListingId, cardId: oldCard, revision: 1);
        _store.FindOfferAsync(ListingId, Arg.Any<CancellationToken>()).Returns(existing);

        await _handler.Handle(Command(revision: 2), CancellationToken.None);

        await _queue.Received(1).RequestAsync(oldCard, Arg.Any<CancellationToken>());
        await _queue.Received(1).RequestAsync(CatalogCardTests.CardId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_MoedaDiferenteDeReal_RetornaErroSemGravar()
    {
        var result = await _handler.Handle(Command(currency: "USD"), CancellationToken.None);

        Assert.Equal(SearchErrors.UnsupportedCurrency, result.Error);
        _store.DidNotReceive().AddOffer(Arg.Any<Offer>());
        await _queue.DidNotReceive().RequestAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_EventoInvalido_RetornaErroSemGravarNemReindexar()
    {
        var result = await _handler.Handle(Command(revision: 0), CancellationToken.None);

        Assert.Equal(SearchErrors.InvalidOffer, result.Error);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
        await _queue.DidNotReceive().RequestAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }
}
