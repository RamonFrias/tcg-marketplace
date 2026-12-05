using System.Runtime.CompilerServices;
using BuildingBlocks.Application;
using Catalog.Application.Abstractions;
using Catalog.Application.UseCases.Imports;
using Catalog.Domain.Cards;
using Catalog.Domain.Imports;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Catalog.Tests.Application;

public class CardImportHandlersTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    private readonly ICardImportRepository _imports = Substitute.For<ICardImportRepository>();
    private readonly ICardRepository _cards = Substitute.For<ICardRepository>();
    private readonly IIntegrationEventPublisher _publisher = Substitute.For<IIntegrationEventPublisher>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly TimeProvider _clock = Substitute.For<TimeProvider>();
    private readonly FakeSource _magic = new(Game.Magic);

    public CardImportHandlersTests()
    {
        _clock.GetUtcNow().Returns(Now);
        _cards.GetCollectorNumbersAsync(Arg.Any<Game>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new HashSet<string>());
    }

    private RequestCardImportHandler RequestHandler() => new([_magic], _imports, _unitOfWork, _clock);

    private RunNextCardImportHandler RunHandler(params ICardSource[] sources) =>
        new(sources.Length == 0 ? [_magic] : sources, _imports, _cards, _publisher, _unitOfWork, _clock);

    private CardImport Claimed(Game game = Game.Magic)
    {
        var cardImport = CardImport.Request(game, "dmu", Now.AddMinutes(-1)).Value;
        _imports.ClaimNextAsync(Now, Now - RunNextCardImportCommand.StaleAfter, Arg.Any<CancellationToken>()).Returns(cardImport);
        return cardImport;
    }

    private static ImportedCard Imported(string number, string name = "Card") =>
        new("DMU", "Dominaria United", number, name, "Rare", "https://img.exemplo/x.png");

    [Fact]
    public async Task Request_JogoComFonte_SalvaPendenteERetornaOId()
    {
        var result = await RequestHandler().Handle(new RequestCardImportCommand("magic", "DMU"), CancellationToken.None);

        Assert.True(result.IsSuccess);
        _imports.Received(1).Add(Arg.Is<CardImport>(i =>
            i.Id.Value == result.Value && i.SetCode == "dmu" && i.Status == CardImportStatus.Pending));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Request_JogoSemFonte_RetornaErroSemSalvar()
    {
        var result = await RequestHandler().Handle(new RequestCardImportCommand("Lorcana", "tfc"), CancellationToken.None);

        Assert.Equal(CardImportErrors.UnsupportedGame, result.Error);
        _imports.DidNotReceive().Add(Arg.Any<CardImport>());
    }

    [Fact]
    public async Task Request_JogoDesconhecido_RetornaErro()
    {
        var result = await RequestHandler().Handle(new RequestCardImportCommand("Xadrez", "x"), CancellationToken.None);

        Assert.Equal(CardErrors.InvalidGame, result.Error);
    }

    [Fact]
    public async Task Request_SemColecao_RetornaErro()
    {
        var result = await RequestHandler().Handle(new RequestCardImportCommand("Magic", " "), CancellationToken.None);

        Assert.Equal(CardErrors.SetCodeRequired, result.Error);
    }

    [Fact]
    public async Task Get_Existente_RetornaOEstado()
    {
        var cardImport = CardImport.Request(Game.Pokemon, "base1", Now).Value;
        _imports.FindAsync(cardImport.Id, Arg.Any<CancellationToken>()).Returns(cardImport);

        var result = await new GetCardImportHandler(_imports).Handle(new GetCardImportQuery(cardImport.Id.Value), CancellationToken.None);

        Assert.Equal(("Pokemon", "base1", "Pending"), (result.Value.Game, result.Value.SetCode, result.Value.Status));
    }

    [Fact]
    public async Task Get_Inexistente_RetornaNaoEncontrado()
    {
        var result = await new GetCardImportHandler(_imports).Handle(new GetCardImportQuery(Guid.NewGuid()), CancellationToken.None);

        Assert.Equal(CardImportErrors.NotFound, result.Error);
    }

    [Fact]
    public async Task Run_NadaPendente_RetornaFalse()
    {
        var result = await RunHandler().Handle(new RunNextCardImportCommand(), CancellationToken.None);

        Assert.False(result.Value);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Run_CardsNovos_CadastraPublicaEConcluiNaColecaoPedida()
    {
        var cardImport = Claimed();
        _magic.Cards.AddRange([Imported("1", "Alpha"), Imported("2", "Beta")]);

        var result = await RunHandler().Handle(new RunNextCardImportCommand(), CancellationToken.None);

        Assert.True(result.Value);
        _cards.Received(2).Add(Arg.Is<Card>(c => c.SetCode == "dmu" && c.Game == Game.Magic));
        _publisher.Received(2).Publish(Arg.Any<BuildingBlocks.Contracts.Catalog.CardRegistered>());
        Assert.Equal(CardImportStatus.Completed, cardImport.Status);
        Assert.Equal(2, cardImport.Imported);
        Assert.Equal("dmu", _magic.RequestedSet);
    }

    [Fact]
    public async Task Run_CardQueJaExiste_IgnoraSemCadastrar()
    {
        var cardImport = Claimed();
        _cards.GetCollectorNumbersAsync(Game.Magic, "dmu", Arg.Any<CancellationToken>()).Returns(new HashSet<string> { "1" });
        _magic.Cards.AddRange([Imported("1"), Imported("2")]);

        await RunHandler().Handle(new RunNextCardImportCommand(), CancellationToken.None);

        _cards.Received(1).Add(Arg.Is<Card>(c => c.CollectorNumber == "2"));
        Assert.Equal((1, 1), (cardImport.Imported, cardImport.Skipped));
    }

    [Fact]
    public async Task Run_NumeroRepetidoNaPropriaFonte_CadastraSoUmaVez()
    {
        var cardImport = Claimed();
        _magic.Cards.AddRange([Imported("7"), Imported("7")]);

        await RunHandler().Handle(new RunNextCardImportCommand(), CancellationToken.None);

        _cards.Received(1).Add(Arg.Any<Card>());
        Assert.Equal((1, 1), (cardImport.Imported, cardImport.Skipped));
    }

    [Fact]
    public async Task Run_CardSemNome_ContaComoInvalido()
    {
        var cardImport = Claimed();
        _magic.Cards.AddRange([Imported("1", name: ""), Imported("2")]);

        await RunHandler().Handle(new RunNextCardImportCommand(), CancellationToken.None);

        Assert.Equal((1, 1), (cardImport.Imported, cardImport.Invalid));
        Assert.Equal(CardImportStatus.Completed, cardImport.Status);
    }

    [Fact]
    public async Task Run_MaisQueUmLote_SalvaACadaLoteENoFim()
    {
        Claimed();
        _magic.Cards.AddRange(Enumerable.Range(1, RunNextCardImportCommand.BatchSize + 1).Select(n => Imported(n.ToString(System.Globalization.CultureInfo.InvariantCulture))));

        await RunHandler().Handle(new RunNextCardImportCommand(), CancellationToken.None);

        // Início, o lote cheio, o card que sobrou e o estado concluído.
        await _unitOfWork.Received(4).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Run_FonteFalha_GravaAFalhaSemOLotePendente()
    {
        var cardImport = Claimed();
        _magic.Cards.Add(Imported("1"));
        _magic.Failure = new CardSourceException("A Scryfall não tem cards na coleção 'dmu'.");

        var result = await RunHandler().Handle(new RunNextCardImportCommand(), CancellationToken.None);

        Assert.True(result.Value);
        Assert.Equal(CardImportStatus.Failed, cardImport.Status);
        Assert.Contains("não tem cards", cardImport.Error, StringComparison.Ordinal);
        await _imports.Received(1).SaveFailureAsync(cardImport, Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Run_GravacaoDoLoteFalha_GravaAFalha()
    {
        var cardImport = Claimed();
        _magic.Cards.Add(Imported("1"));
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(1), Task.FromException<int>(new DuplicateKeyException("dup", new InvalidOperationException())));

        await RunHandler().Handle(new RunNextCardImportCommand(), CancellationToken.None);

        Assert.Equal(CardImportStatus.Failed, cardImport.Status);
        await _imports.Received(1).SaveFailureAsync(cardImport, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Run_SemFonteParaOJogo_Falha()
    {
        var cardImport = Claimed(Game.Pokemon);

        await RunHandler(_magic).Handle(new RunNextCardImportCommand(), CancellationToken.None);

        Assert.Equal(CardImportStatus.Failed, cardImport.Status);
        Assert.Equal(CardImportErrors.UnsupportedGame.Message, cardImport.Error);
    }

    [Fact]
    public async Task Run_Cancelado_NaoGravaFalha()
    {
        Claimed();
        _magic.Failure = new OperationCanceledException();

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            RunHandler().Handle(new RunNextCardImportCommand(), CancellationToken.None));
        await _imports.DidNotReceive().SaveFailureAsync(Arg.Any<CardImport>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Request_ColecaoJaNaFila_DevolveOPedidoExistenteSemCriarOutro()
    {
        var active = CardImport.Request(Game.Magic, "dmu", Now.AddMinutes(-1)).Value;
        _imports.FindActiveAsync(Game.Magic, "dmu", Arg.Any<CancellationToken>()).Returns(active);

        var result = await RequestHandler().Handle(new RequestCardImportCommand("Magic", "DMU"), CancellationToken.None);

        Assert.Equal(active.Id.Value, result.Value);
        _imports.DidNotReceive().Add(Arg.Any<CardImport>());
    }

    [Fact]
    public async Task Request_OutroPedidoEntrouNaCorrida_DevolveOPedidoQueGanhou()
    {
        var winner = CardImport.Request(Game.Magic, "dmu", Now).Value;
        _imports.FindActiveAsync(Game.Magic, "dmu", Arg.Any<CancellationToken>()).Returns(null, winner);
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<int>(new DuplicateKeyException("dup", new InvalidOperationException())));

        var result = await RequestHandler().Handle(new RequestCardImportCommand("Magic", "dmu"), CancellationToken.None);

        Assert.Equal(winner.Id.Value, result.Value);
    }

    [Fact]
    public async Task Run_LoteGravado_RenovaOSinalDeVida()
    {
        var cardImport = Claimed();
        var later = Now.AddMinutes(3);
        _clock.GetUtcNow().Returns(Now, Now, later);
        _magic.Cards.Add(Imported("1"));

        await RunHandler().Handle(new RunNextCardImportCommand(), CancellationToken.None);

        Assert.Equal(later, cardImport.HeartbeatAt);
    }

    [Fact]
    public async Task Run_LoteFalhaAoGravar_NaoContaOsCardsPerdidos()
    {
        var cardImport = Claimed();
        _magic.Cards.AddRange([Imported("1"), Imported("2")]);
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(1), Task.FromException<int>(new DuplicateKeyException("dup", new InvalidOperationException())));

        await RunHandler().Handle(new RunNextCardImportCommand(), CancellationToken.None);

        Assert.Equal(0, cardImport.Imported);
        Assert.Equal(CardImportStatus.Failed, cardImport.Status);
    }

    [Fact]
    public async Task Run_SoAGravacaoDoEstadoConcluidoFalha_GravaConcluida()
    {
        var cardImport = Claimed();
        _magic.Cards.Add(Imported("1"));
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(1), Task.FromResult(1), Task.FromException<int>(new TimeoutException("db")));

        await RunHandler().Handle(new RunNextCardImportCommand(), CancellationToken.None);

        // Todos os cards já estavam gravados: o estado concluído é o verdadeiro.
        Assert.Equal(CardImportStatus.Completed, cardImport.Status);
        Assert.Equal(1, cardImport.Imported);
        await _imports.Received(1).SaveFailureAsync(cardImport, Arg.Any<CancellationToken>());
    }

    private sealed class FakeSource(Game game) : ICardSource
    {
        public List<ImportedCard> Cards { get; } = [];

        public Exception? Failure { get; set; }

        public string? RequestedSet { get; private set; }

        public Game Game => game;

        public async IAsyncEnumerable<ImportedCard> GetSetAsync(string setCode, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            RequestedSet = setCode;
            foreach (var card in Cards)
            {
                await Task.Yield();
                yield return card;
            }

            if (Failure is not null)
            {
                throw Failure;
            }
        }
    }
}
