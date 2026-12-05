using BuildingBlocks.Application;
using Inventory.Application.Abstractions;
using Inventory.Application.UseCases.References;
using Inventory.Domain.References;
using NSubstitute;

namespace Inventory.Tests.Application;

public class RegisterKnownReferencesHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    private readonly IReferenceRepository _references = Substitute.For<IReferenceRepository>();
    private readonly IInbox _inbox = Substitute.For<IInbox>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly TimeProvider _clock = Substitute.For<TimeProvider>();

    public RegisterKnownReferencesHandlerTests() => _clock.GetUtcNow().Returns(Now);

    private RegisterKnownShopHandler ShopHandler => new(_references, _inbox, _unitOfWork, _clock);

    private RegisterKnownCardHandler CardHandler => new(_references, _inbox, _unitOfWork, _clock);

    private static RegisterKnownShopCommand ShopCommand(Guid messageId, Guid shopId, string name = "Toca do Dragão") =>
        new(messageId, shopId, "toca-do-dragao", name, "Campinas", "SP");

    private static RegisterKnownCardCommand CardCommand(Guid messageId, Guid cardId) =>
        new(messageId, cardId, "Magic", "dem1", "Demonstração", "007", "Dragão de Cristal");

    [Fact]
    public async Task Shop_LojaNova_GuardaMarcaNoInboxESalvaJuntos()
    {
        var messageId = Guid.CreateVersion7();
        var shopId = Guid.CreateVersion7();

        var result = await ShopHandler.Handle(ShopCommand(messageId, shopId), CancellationToken.None);

        Assert.True(result.IsSuccess);
        _references.Received(1).AddShop(Arg.Is<KnownShop>(s => s.ShopId == shopId && s.Name == "Toca do Dragão"));
        _inbox.Received(1).MarkProcessed(messageId, RegisterKnownShopHandler.Consumer);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Shop_MensagemJaProcessada_NaoRepeteOEfeito()
    {
        var messageId = Guid.CreateVersion7();
        _inbox.HasProcessedAsync(messageId, RegisterKnownShopHandler.Consumer, Arg.Any<CancellationToken>()).Returns(true);

        var result = await ShopHandler.Handle(ShopCommand(messageId, Guid.CreateVersion7()), CancellationToken.None);

        Assert.True(result.IsSuccess);
        _references.DidNotReceive().AddShop(Arg.Any<KnownShop>());
        _inbox.DidNotReceive().MarkProcessed(Arg.Any<Guid>(), Arg.Any<string>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Shop_LojaJaConhecida_AtualizaSemInserirDeNovo()
    {
        var shopId = Guid.CreateVersion7();
        var existing = KnownShop.Create(shopId, "toca", "Toca Antiga", "Campinas", "SP", Now.AddDays(-1)).Value;
        _references.FindShopAsync(shopId, Arg.Any<CancellationToken>()).Returns(existing);

        var result = await ShopHandler.Handle(ShopCommand(Guid.CreateVersion7(), shopId), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("Toca do Dragão", existing.Name);
        Assert.Equal(Now, existing.UpdatedAt);
        _references.DidNotReceive().AddShop(Arg.Any<KnownShop>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Shop_EventoComDono_GuardaODono()
    {
        var owner = Guid.CreateVersion7();

        await ShopHandler.Handle(ShopCommand(Guid.CreateVersion7(), Guid.CreateVersion7()) with { OwnerId = owner }, CancellationToken.None);

        _references.Received(1).AddShop(Arg.Is<KnownShop>(s => s.OwnerId == owner));
    }

    [Fact]
    public async Task Shop_ReentregaSemDono_NaoApagaODonoConhecido()
    {
        var shopId = Guid.CreateVersion7();
        var owner = Guid.CreateVersion7();
        var existing = KnownShop.Create(shopId, "toca", "Toca", "Campinas", "SP", Now.AddDays(-1), owner).Value;
        _references.FindShopAsync(shopId, Arg.Any<CancellationToken>()).Returns(existing);

        await ShopHandler.Handle(ShopCommand(Guid.CreateVersion7(), shopId), CancellationToken.None);

        Assert.Equal(owner, existing.OwnerId);
    }

    [Fact]
    public async Task Shop_EventoInvalido_RetornaErroSemSalvar()
    {
        var result = await ShopHandler.Handle(ShopCommand(Guid.CreateVersion7(), Guid.CreateVersion7(), name: " "), CancellationToken.None);

        Assert.Equal(KnownReferenceErrors.InvalidShop, result.Error);
        _inbox.DidNotReceive().MarkProcessed(Arg.Any<Guid>(), Arg.Any<string>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Card_CardNovo_GuardaMarcaNoInboxESalvaJuntos()
    {
        var messageId = Guid.CreateVersion7();
        var cardId = Guid.CreateVersion7();

        var result = await CardHandler.Handle(CardCommand(messageId, cardId), CancellationToken.None);

        Assert.True(result.IsSuccess);
        _references.Received(1).AddCard(Arg.Is<KnownCard>(c => c.CardId == cardId && c.Game == "Magic"));
        _inbox.Received(1).MarkProcessed(messageId, RegisterKnownCardHandler.Consumer);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Card_MensagemJaProcessada_NaoRepeteOEfeito()
    {
        var messageId = Guid.CreateVersion7();
        _inbox.HasProcessedAsync(messageId, RegisterKnownCardHandler.Consumer, Arg.Any<CancellationToken>()).Returns(true);

        var result = await CardHandler.Handle(CardCommand(messageId, Guid.CreateVersion7()), CancellationToken.None);

        Assert.True(result.IsSuccess);
        _references.DidNotReceive().AddCard(Arg.Any<KnownCard>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Card_CardJaConhecido_AtualizaSemInserirDeNovo()
    {
        var cardId = Guid.CreateVersion7();
        var existing = KnownCard.Create(cardId, "Magic", "dem1", "Demo", "007", "Nome Antigo", Now.AddDays(-1)).Value;
        _references.FindCardAsync(cardId, Arg.Any<CancellationToken>()).Returns(existing);

        var result = await CardHandler.Handle(CardCommand(Guid.CreateVersion7(), cardId), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("Dragão de Cristal", existing.Name);
        _references.DidNotReceive().AddCard(Arg.Any<KnownCard>());
    }

    [Fact]
    public void Consumidores_TemNomesDiferentes()
    {
        Assert.NotEqual(RegisterKnownShopHandler.Consumer, RegisterKnownCardHandler.Consumer);
    }
}
