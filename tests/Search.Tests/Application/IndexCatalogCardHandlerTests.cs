using BuildingBlocks.Application;
using NSubstitute;
using Search.Application.Abstractions;
using Search.Application.UseCases.Cards;
using Search.Domain;
using Search.Domain.Cards;
using Search.Tests.Domain;

namespace Search.Tests.Application;

public class IndexCatalogCardHandlerTests
{
    private readonly ISearchStore _store = Substitute.For<ISearchStore>();
    private readonly IReindexQueue _queue = Substitute.For<IReindexQueue>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly TimeProvider _clock = Substitute.For<TimeProvider>();
    private readonly IndexCatalogCardHandler _handler;

    public IndexCatalogCardHandlerTests()
    {
        _clock.GetUtcNow().Returns(CatalogCardTests.Now);
        _handler = new IndexCatalogCardHandler(_store, _queue, _unitOfWork, _clock);
    }

    private static IndexCatalogCardCommand Command(string name = "Charizard ex") =>
        new(CatalogCardTests.CardId, "Pokemon", "OBF", "Obsidian Flames", "125", name, "DoubleRare", null);

    [Fact]
    public async Task Handle_CardNovo_GuardaEPedeReindexacao()
    {
        var result = await _handler.Handle(Command(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        _store.Received(1).AddCard(Arg.Is<CatalogCard>(card => card.CardId == CatalogCardTests.CardId && card.Name == "Charizard ex"));
        Received.InOrder(() =>
        {
            _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>());
            _queue.RequestAsync(CatalogCardTests.CardId, Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task Handle_CardConhecido_AtualizaSemAdicionar()
    {
        var existing = CatalogCardTests.Charizard();
        _store.FindCardAsync(CatalogCardTests.CardId, Arg.Any<CancellationToken>()).Returns(existing);

        await _handler.Handle(Command("Charizard ex (promo)"), CancellationToken.None);

        Assert.Equal("Charizard ex (promo)", existing.Name);
        _store.DidNotReceive().AddCard(Arg.Any<CatalogCard>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        await _queue.Received(1).RequestAsync(CatalogCardTests.CardId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_EventoSemNome_RetornaErroSemGravarNemReindexar()
    {
        var result = await _handler.Handle(Command(name: " "), CancellationToken.None);

        Assert.Equal(SearchErrors.InvalidCard, result.Error);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
        await _queue.DidNotReceive().RequestAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }
}
