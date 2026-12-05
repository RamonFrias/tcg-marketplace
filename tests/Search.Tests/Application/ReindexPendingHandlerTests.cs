using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Search.Application.Abstractions;
using Search.Application.UseCases.Reindex;
using Search.Domain.Cards;
using Search.Domain.Documents;
using Search.Domain.Offers;
using Search.Tests.Domain;

namespace Search.Tests.Application;

public class ReindexPendingHandlerTests
{
    private readonly ISearchStore _store = Substitute.For<ISearchStore>();
    private readonly IReindexQueue _queue = Substitute.For<IReindexQueue>();
    private readonly ICardIndex _index = Substitute.For<ICardIndex>();
    private readonly TimeProvider _clock = Substitute.For<TimeProvider>();
    private readonly ReindexPendingHandler _handler;

    public ReindexPendingHandlerTests()
    {
        _clock.GetUtcNow().Returns(CatalogCardTests.Now);
        _handler = new ReindexPendingHandler(_queue, _store, _index, _clock);
    }

    private IReadOnlyDictionary<Guid, string>? LastFailures { get; set; }

    // O substituto da fila chama o trabalho com os ids "travados", como a implementação real faz dentro da transação.
    private void QueueHolds(params Guid[] cardIds) =>
        _queue.ProcessAsync(Arg.Any<int>(), Arg.Any<ReindexWork>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                if (cardIds.Length > 0)
                {
                    LastFailures = await call.Arg<ReindexWork>()(cardIds, CancellationToken.None);
                }

                return cardIds.Length;
            });

    [Fact]
    public async Task Handle_CardsPendentes_IndexaUmDocumentoPorCardComAsOfertasDele()
    {
        var charizard = CatalogCardTests.Charizard();
        var pikachu = CatalogCardTests.Charizard(Guid.CreateVersion7());
        QueueHolds(charizard.CardId, pikachu.CardId);
        _store.GetCardsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns([charizard, pikachu]);
        _store.GetOffersAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns([OfferTests.Create(cardId: charizard.CardId, price: 9m), OfferTests.Create(cardId: pikachu.CardId, price: 3m)]);

        var result = await _handler.Handle(new ReindexPendingCommand(), CancellationToken.None);

        Assert.Equal(2, result.Value);
        await _index.Received(1).IndexAsync(
            Arg.Is<IReadOnlyCollection<CardDocument>>(documents =>
                documents.Count == 2
                && documents.Single(d => d.CardId == charizard.CardId).MinPrice == 9m
                && documents.Single(d => d.CardId == pikachu.CardId).MinPrice == 3m),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_CardAindaDesconhecido_PulaSemIndexar()
    {
        // Oferta chegou antes do card: quando o CardRegistered chegar, ele pede a reindexação de novo.
        QueueHolds(CatalogCardTests.CardId);
        _store.GetCardsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<CatalogCard>());
        _store.GetOffersAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns([OfferTests.Create()]);

        var result = await _handler.Handle(new ReindexPendingCommand(), CancellationToken.None);

        Assert.Equal(1, result.Value);
        await _index.DidNotReceive().IndexAsync(Arg.Any<IReadOnlyCollection<CardDocument>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_FilaVazia_NaoConsultaNada()
    {
        QueueHolds();

        var result = await _handler.Handle(new ReindexPendingCommand(), CancellationToken.None);

        Assert.Equal(0, result.Value);
        await _store.DidNotReceive().GetCardsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_OpenSearchFora_PropagaAExcecaoParaAFila()
    {
        QueueHolds(CatalogCardTests.CardId);
        _store.GetCardsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns([CatalogCardTests.Charizard()]);
        _store.GetOffersAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<Offer>());
        _index.IndexAsync(Arg.Any<IReadOnlyCollection<CardDocument>>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("OpenSearch fora"));

        await Assert.ThrowsAsync<HttpRequestException>(() => _handler.Handle(new ReindexPendingCommand(), CancellationToken.None));
    }

    [Fact]
    public async Task Handle_DocumentoRecusado_DevolveOsRecusadosParaAFilaAdiar()
    {
        var charizard = CatalogCardTests.Charizard();
        QueueHolds(charizard.CardId);
        _store.GetCardsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns([charizard]);
        _store.GetOffersAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<Offer>());
        var rejected = new Dictionary<Guid, string> { [charizard.CardId] = "mapper_parsing_exception" };
        _index.IndexAsync(Arg.Any<IReadOnlyCollection<CardDocument>>(), Arg.Any<CancellationToken>()).Returns(rejected);

        await _handler.Handle(new ReindexPendingCommand(), CancellationToken.None);

        Assert.Equal(rejected, LastFailures);
    }

    [Fact]
    public async Task Handle_TudoIndexado_NenhumaFalhaParaAFila()
    {
        QueueHolds(CatalogCardTests.CardId);
        _store.GetCardsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns([CatalogCardTests.Charizard()]);
        _store.GetOffersAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<Offer>());
        _index.IndexAsync(Arg.Any<IReadOnlyCollection<CardDocument>>(), Arg.Any<CancellationToken>()).Returns(new Dictionary<Guid, string>());

        await _handler.Handle(new ReindexPendingCommand(), CancellationToken.None);

        Assert.Empty(LastFailures!);
    }

    [Fact]
    public async Task Handle_TamanhoDoLote_RepassaParaAFila()
    {
        QueueHolds();

        await _handler.Handle(new ReindexPendingCommand(MaxCards: 7), CancellationToken.None);

        await _queue.Received(1).ProcessAsync(7, Arg.Any<ReindexWork>(), Arg.Any<CancellationToken>());
    }
}
