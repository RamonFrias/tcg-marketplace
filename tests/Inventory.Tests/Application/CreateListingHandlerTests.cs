using BuildingBlocks.Application;
using BuildingBlocks.Contracts.Inventory;
using BuildingBlocks.SharedKernel;
using Inventory.Application.Abstractions;
using Inventory.Application.UseCases.Listings.CreateListing;
using Inventory.Domain.Listings;
using Inventory.Domain.References;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Inventory.Tests.Application;

public class CreateListingHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid ShopId = Guid.CreateVersion7();
    private static readonly Guid CardId = Guid.CreateVersion7();
    private static readonly Guid OwnerId = Guid.CreateVersion7();

    private readonly IListingRepository _listings = Substitute.For<IListingRepository>();
    private readonly IReferenceRepository _references = Substitute.For<IReferenceRepository>();
    private readonly IIntegrationEventPublisher _publisher = Substitute.For<IIntegrationEventPublisher>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly TimeProvider _clock = Substitute.For<TimeProvider>();
    private readonly CreateListingHandler _handler;

    public CreateListingHandlerTests()
    {
        _clock.GetUtcNow().Returns(Now);
        _references.FindShopAsync(ShopId, Arg.Any<CancellationToken>()).Returns(Shop(OwnerId));
        _references.CardExistsAsync(CardId, Arg.Any<CancellationToken>()).Returns(true);
        _handler = new CreateListingHandler(_listings, _references, _publisher, _unitOfWork, _clock);
    }

    private static KnownShop Shop(Guid? owner) => KnownShop.Create(ShopId, "loja", "Loja", "Recife", "PE", Now, owner).Value;

    private static CreateListingCommand Command(string condition = "nm", decimal price = 12.5m, Actor? actor = null) =>
        new(ShopId, CardId, condition, "pt", true, "1ª edição", price, 3, actor ?? new Actor(OwnerId, IsAdmin: false));

    [Fact]
    public async Task Handle_LojistaQueNaoEDono_RetornaProibidoSemSalvar()
    {
        var result = await _handler.Handle(Command(actor: new Actor(Guid.CreateVersion7(), IsAdmin: false)), CancellationToken.None);

        Assert.Equal(ListingErrors.NotShopOwner, result.Error);
        await AssertNothingSaved();
    }

    [Fact]
    public async Task Handle_SemQuemPede_RetornaProibido()
    {
        var result = await _handler.Handle(Command() with { Actor = null }, CancellationToken.None);

        Assert.Equal(ListingErrors.NotShopOwner, result.Error);
    }

    [Fact]
    public async Task Handle_AdminEmLojaSemDono_Cadastra()
    {
        _references.FindShopAsync(ShopId, Arg.Any<CancellationToken>()).Returns(Shop(owner: null));

        var result = await _handler.Handle(Command(actor: new Actor(Guid.CreateVersion7(), IsAdmin: true)), CancellationToken.None);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task Handle_LojistaEmLojaSemDono_RetornaProibido()
    {
        _references.FindShopAsync(ShopId, Arg.Any<CancellationToken>()).Returns(Shop(owner: null));

        var result = await _handler.Handle(Command(), CancellationToken.None);

        Assert.Equal(ListingErrors.NotShopOwner, result.Error);
    }

    [Fact]
    public async Task Handle_OfertaNova_SalvaERetornaOId()
    {
        var result = await _handler.Handle(Command(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        _listings.Received(1).Add(Arg.Is<Listing>(l =>
            l.Id.Value == result.Value
            && l.ShopId == ShopId
            && l.CardId == CardId
            && l.Condition == CardCondition.NearMint
            && l.Language == "PT"
            && l.Price == Money.Brl(12.5m)
            && l.Quantity == 3
            && l.CreatedAt == Now));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_OfertaNova_PublicaListingUpdatedNaRevisaoUm()
    {
        var result = await _handler.Handle(Command(), CancellationToken.None);

        _publisher.Received(1).Publish(Arg.Is<ListingUpdated>(e =>
            e.ListingId == result.Value
            && e.ShopId == ShopId
            && e.CardId == CardId
            && e.Condition == "NM"
            && e.Price == 12.5m
            && e.Quantity == 3
            && e.Revision == 1
            && e.OccurredAt == Now));
    }

    [Fact]
    public async Task Handle_VarianteRepetida_NaoPublica()
    {
        _listings.VariantExistsAsync(Arg.Any<Listing>(), Arg.Any<CancellationToken>()).Returns(true);

        await _handler.Handle(Command(), CancellationToken.None);

        _publisher.DidNotReceive().Publish(Arg.Any<ListingUpdated>());
    }

    [Fact]
    public async Task Handle_LojaDesconhecida_RetornaErroSemSalvar()
    {
        _references.FindShopAsync(ShopId, Arg.Any<CancellationToken>()).Returns((KnownShop?)null);

        var result = await _handler.Handle(Command(), CancellationToken.None);

        Assert.Equal(ListingErrors.UnknownShop, result.Error);
        await AssertNothingSaved();
    }

    [Fact]
    public async Task Handle_CardDesconhecido_RetornaErroSemSalvar()
    {
        _references.CardExistsAsync(CardId, Arg.Any<CancellationToken>()).Returns(false);

        var result = await _handler.Handle(Command(), CancellationToken.None);

        Assert.Equal(ListingErrors.UnknownCard, result.Error);
        await AssertNothingSaved();
    }

    [Fact]
    public async Task Handle_VarianteJaOfertadaPelaLoja_RetornaConflitoSemSalvar()
    {
        _listings.VariantExistsAsync(Arg.Any<Listing>(), Arg.Any<CancellationToken>()).Returns(true);

        var result = await _handler.Handle(Command(), CancellationToken.None);

        Assert.Equal(ListingErrors.AlreadyExists, result.Error);
        await AssertNothingSaved();
    }

    [Fact]
    public async Task Handle_ChaveDuplicadaAoSalvar_RetornaConflito()
    {
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new DuplicateKeyException("listings", new InvalidOperationException()));

        var result = await _handler.Handle(Command(), CancellationToken.None);

        Assert.Equal(ListingErrors.AlreadyExists, result.Error);
    }

    [Fact]
    public async Task Handle_CondicaoDesconhecida_RetornaErroSemConsultarReferencias()
    {
        var result = await _handler.Handle(Command(condition: "EX"), CancellationToken.None);

        Assert.Equal(ListingErrors.InvalidCondition, result.Error);
        await _references.DidNotReceive().FindShopAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        await AssertNothingSaved();
    }

    [Fact]
    public async Task Handle_PrecoNegativo_RetornaErroDoMoney()
    {
        var result = await _handler.Handle(Command(price: -1m), CancellationToken.None);

        Assert.Equal(MoneyErrors.NegativeAmount, result.Error);
        await AssertNothingSaved();
    }

    private async Task AssertNothingSaved()
    {
        _listings.DidNotReceive().Add(Arg.Any<Listing>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }
}
