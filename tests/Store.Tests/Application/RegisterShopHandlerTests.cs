using BuildingBlocks.Application;
using BuildingBlocks.Contracts;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Store.Application.Abstractions;
using Store.Application.UseCases.Shops.RegisterShop;
using Store.Domain.Shops;

namespace Store.Tests.Application;

public class RegisterShopHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    private readonly IShopRepository _shops = Substitute.For<IShopRepository>();
    private readonly IIntegrationEventPublisher _publisher = Substitute.For<IIntegrationEventPublisher>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly TimeProvider _clock = Substitute.For<TimeProvider>();
    private readonly RegisterShopHandler _handler;

    public RegisterShopHandlerTests()
    {
        _clock.GetUtcNow().Returns(Now);
        _handler = new RegisterShopHandler(_shops, _publisher, _unitOfWork, _clock);
    }

    private static readonly Guid OwnerId = Guid.CreateVersion7();

    private static RegisterShopCommand Command(string name = "Toca do Dragão", string? slug = null) =>
        new(name, slug, "Campinas", "SP", "Cards avulsos.", OwnerId);

    [Fact]
    public async Task Handle_LojaNova_SalvaERetornaOId()
    {
        var result = await _handler.Handle(Command(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        _shops.Received(1).Add(Arg.Is<Shop>(s =>
            s.Id.Value == result.Value && s.Slug.Value == "toca-do-dragao" && s.RegisteredAt == Now));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_LojaNova_PublicaShopRegisteredNoOutboxComOsDadosDaLoja()
    {
        var result = await _handler.Handle(Command(), CancellationToken.None);

        _publisher.Received(1).Publish(Arg.Is<BuildingBlocks.Contracts.Store.ShopRegistered>(e =>
            e.EventId != Guid.Empty
            && e.ShopId == result.Value
            && e.Slug == "toca-do-dragao"
            && e.Name == "Toca do Dragão"
            && e.City == "Campinas"
            && e.State == "SP"
            && e.OwnerId == OwnerId
            && e.OccurredAt == Now));
        _shops.Received(1).Add(Arg.Is<Shop>(s => s.OwnerId == OwnerId));
    }

    [Fact]
    public async Task Handle_SlugJaUsado_RetornaConflitoSemSalvar()
    {
        _shops.SlugExistsAsync("toca-do-dragao", Arg.Any<CancellationToken>()).Returns(true);

        var result = await _handler.Handle(Command(), CancellationToken.None);

        Assert.Equal(ShopErrors.SlugAlreadyTaken, result.Error);
        _shops.DidNotReceive().Add(Arg.Any<Shop>());
        _publisher.DidNotReceive().Publish(Arg.Any<IIntegrationEvent>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_SlugInformado_ConfereOSlugInformado()
    {
        await _handler.Handle(Command(slug: "Toca-Campinas"), CancellationToken.None);

        await _shops.Received(1).SlugExistsAsync("toca-campinas", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_ChaveDuplicadaAoSalvar_RetornaConflito()
    {
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new DuplicateKeyException("shops", new InvalidOperationException()));

        var result = await _handler.Handle(Command(), CancellationToken.None);

        Assert.Equal(ShopErrors.SlugAlreadyTaken, result.Error);
    }

    [Fact]
    public async Task Handle_RegraDoDominioViolada_DevolveOErroSemConsultarNemSalvar()
    {
        var result = await _handler.Handle(Command(name: " "), CancellationToken.None);

        Assert.Equal(ShopErrors.NameRequired, result.Error);
        await _shops.DidNotReceive().SlugExistsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        _shops.DidNotReceive().Add(Arg.Any<Shop>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }
}
