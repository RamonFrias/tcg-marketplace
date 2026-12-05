using Catalog.Domain.Cards;
using Catalog.Domain.Imports;

namespace Catalog.Tests.Domain;

public class CardImportTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    private static CardImport Requested() => CardImport.Request(Game.Magic, " DMU ", Now).Value;

    private static CardImport Running()
    {
        var cardImport = Requested();
        cardImport.Start(Now.AddSeconds(5));
        return cardImport;
    }

    [Fact]
    public void Request_DadosValidos_NascePendenteComCodigoEmMinusculas()
    {
        var cardImport = Requested();

        Assert.Equal(Game.Magic, cardImport.Game);
        Assert.Equal("dmu", cardImport.SetCode);
        Assert.Equal(CardImportStatus.Pending, cardImport.Status);
        Assert.Equal(Now, cardImport.RequestedAt);
        Assert.Null(cardImport.StartedAt);
        Assert.NotEqual(Guid.Empty, cardImport.Id.Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void Request_SemColecao_RetornaErro(string? setCode)
    {
        var result = CardImport.Request(Game.Magic, setCode, Now);

        Assert.Equal(CardErrors.SetCodeRequired, result.Error);
    }

    [Fact]
    public void Request_ColecaoLongaDemais_RetornaErro()
    {
        var result = CardImport.Request(Game.Magic, new string('x', Card.MaxSetCodeLength + 1), Now);

        Assert.Equal("Card.SetCodeTooLong", result.Error.Code);
    }

    [Fact]
    public void Request_JogoInvalido_RetornaErro()
    {
        Assert.Equal(CardErrors.InvalidGame, CardImport.Request((Game)99, "dmu", Now).Error);
    }

    [Fact]
    public void Start_Pendente_FicaEmAndamento()
    {
        var cardImport = Requested();

        var result = cardImport.Start(Now.AddSeconds(5));

        Assert.True(result.IsSuccess);
        Assert.Equal(CardImportStatus.Running, cardImport.Status);
        Assert.Equal(Now.AddSeconds(5), cardImport.StartedAt);
    }

    [Fact]
    public void Start_EmAndamentoParada_RecomecaComContadoresZerados()
    {
        var cardImport = Running();
        cardImport.CountImported();
        cardImport.CountSkipped();
        cardImport.CountInvalid();

        var result = cardImport.Start(Now.AddMinutes(30));

        Assert.True(result.IsSuccess);
        Assert.Equal((0, 0, 0), (cardImport.Imported, cardImport.Skipped, cardImport.Invalid));
        Assert.Equal(Now.AddMinutes(30), cardImport.StartedAt);
    }

    [Fact]
    public void Start_Terminada_RetornaErro()
    {
        var cardImport = Running();
        cardImport.Complete(Now.AddMinutes(1));

        Assert.Equal(CardImportErrors.AlreadyFinished, cardImport.Start(Now.AddMinutes(2)).Error);
    }

    [Fact]
    public void Contadores_SomamUmPorChamada()
    {
        var cardImport = Running();

        cardImport.CountImported();
        cardImport.CountImported(1);
        cardImport.CountSkipped();
        cardImport.CountInvalid();

        Assert.Equal((2, 1, 1), (cardImport.Imported, cardImport.Skipped, cardImport.Invalid));
    }

    [Fact]
    public void CountImported_LoteInteiro_SomaOTamanhoEIgnoraNegativo()
    {
        var cardImport = Running();

        cardImport.CountImported(100);
        cardImport.CountImported(-5);

        Assert.Equal(100, cardImport.Imported);
    }

    [Fact]
    public void Start_E_Heartbeat_AtualizamOSinalDeVida()
    {
        var cardImport = Running();
        Assert.Equal(Now.AddSeconds(5), cardImport.HeartbeatAt);

        cardImport.Heartbeat(Now.AddMinutes(4));

        Assert.Equal(Now.AddMinutes(4), cardImport.HeartbeatAt);
    }

    [Fact]
    public void Complete_EmAndamento_TerminaComData()
    {
        var cardImport = Running();

        var result = cardImport.Complete(Now.AddMinutes(1));

        Assert.True(result.IsSuccess);
        Assert.Equal(CardImportStatus.Completed, cardImport.Status);
        Assert.Equal(Now.AddMinutes(1), cardImport.FinishedAt);
    }

    [Fact]
    public void Complete_Pendente_RetornaErro()
    {
        Assert.Equal(CardImportErrors.NotRunning, Requested().Complete(Now).Error);
    }

    [Fact]
    public void Fail_EmAndamento_GuardaOErroCortadoNoLimite()
    {
        var cardImport = Running();

        var result = cardImport.Fail(new string('e', CardImport.MaxErrorLength + 50), Now.AddMinutes(1));

        Assert.True(result.IsSuccess);
        Assert.Equal(CardImportStatus.Failed, cardImport.Status);
        Assert.Equal(CardImport.MaxErrorLength, cardImport.Error!.Length);
        Assert.Equal(Now.AddMinutes(1), cardImport.FinishedAt);
    }

    [Fact]
    public void Fail_MensagemVazia_GuardaErroDesconhecido()
    {
        var cardImport = Running();

        cardImport.Fail(" ", Now);

        Assert.Equal("Erro desconhecido.", cardImport.Error);
    }

    [Fact]
    public void Fail_Pendente_RetornaErro()
    {
        Assert.Equal(CardImportErrors.NotRunning, Requested().Fail("x", Now).Error);
    }
}
