using BuildingBlocks.Application;
using BuildingBlocks.Contracts.Inventory;
using BuildingBlocks.SharedKernel;
using Inventory.Application.Abstractions;
using Inventory.Application.UseCases.Listings.ChangeListing;
using Inventory.Domain.Listings;
using Inventory.Tests.Domain;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Inventory.Tests.Application;

public class ChangeListingHandlersTests
{
    private static readonly DateTimeOffset Later = new(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);

    private readonly IListingRepository _listings = Substitute.For<IListingRepository>();
    private readonly IIntegrationEventPublisher _publisher = Substitute.For<IIntegrationEventPublisher>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly TimeProvider _clock = Substitute.For<TimeProvider>();
    private readonly Listing _listing = ListingTests.Create().Value;

    public ChangeListingHandlersTests()
    {
        _clock.GetUtcNow().Returns(Later);
        _listings.GetByIdAsync(_listing.Id, Arg.Any<CancellationToken>()).Returns(_listing);
    }

    private ChangeListingPriceHandler PriceHandler => new(_listings, _publisher, _unitOfWork, _clock);

    private ChangeListingStockHandler StockHandler => new(_listings, _publisher, _unitOfWork, _clock);

    [Fact]
    public async Task ChangePrice_OfertaExistente_AtualizaESalva()
    {
        var result = await PriceHandler.Handle(new ChangeListingPriceCommand(_listing.Id.Value, 20m), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(Money.Brl(20m), _listing.Price);
        Assert.Equal(Later, _listing.UpdatedAt);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ChangePrice_OfertaInexistente_RetornaNotFound()
    {
        var result = await PriceHandler.Handle(new ChangeListingPriceCommand(Guid.CreateVersion7(), 20m), CancellationToken.None);

        Assert.Equal(ListingErrors.NotFound, result.Error);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ChangePrice_PrecoZero_RetornaErroSemSalvar()
    {
        var result = await PriceHandler.Handle(new ChangeListingPriceCommand(_listing.Id.Value, 0m), CancellationToken.None);

        Assert.Equal(ListingErrors.PriceMustBePositive, result.Error);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ChangePrice_AlteradaAoMesmoTempo_RetornaConflitoDeConcorrencia()
    {
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new ConcurrencyConflictException("listings", new InvalidOperationException()));

        var result = await PriceHandler.Handle(new ChangeListingPriceCommand(_listing.Id.Value, 20m), CancellationToken.None);

        Assert.Equal(ListingErrors.ConcurrencyConflict, result.Error);
    }

    [Fact]
    public async Task ChangeStock_OfertaExistente_AtualizaESalva()
    {
        var result = await StockHandler.Handle(new ChangeListingStockCommand(_listing.Id.Value, 0), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, _listing.Quantity);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ChangeStock_OfertaInexistente_RetornaNotFound()
    {
        var result = await StockHandler.Handle(new ChangeListingStockCommand(Guid.CreateVersion7(), 1), CancellationToken.None);

        Assert.Equal(ListingErrors.NotFound, result.Error);
    }

    [Fact]
    public async Task ChangeStock_QuantidadeNegativa_RetornaErroSemSalvar()
    {
        var result = await StockHandler.Handle(new ChangeListingStockCommand(_listing.Id.Value, -1), CancellationToken.None);

        Assert.Equal(ListingErrors.InvalidQuantity, result.Error);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ChangeStock_AlteradaAoMesmoTempo_RetornaConflitoDeConcorrencia()
    {
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new ConcurrencyConflictException("listings", new InvalidOperationException()));

        var result = await StockHandler.Handle(new ChangeListingStockCommand(_listing.Id.Value, 7), CancellationToken.None);

        Assert.Equal(ListingErrors.ConcurrencyConflict, result.Error);
    }

    [Fact]
    public async Task ChangePrice_PrecoNovo_PublicaListingUpdatedComARevisaoNova()
    {
        await PriceHandler.Handle(new ChangeListingPriceCommand(_listing.Id.Value, 20m), CancellationToken.None);

        _publisher.Received(1).Publish(Arg.Is<ListingUpdated>(e =>
            e.ListingId == _listing.Id.Value && e.Price == 20m && e.Revision == 2 && e.OccurredAt == Later));
    }

    [Fact]
    public async Task ChangePrice_MesmoPreco_NaoPublicaNemSalva()
    {
        await PriceHandler.Handle(new ChangeListingPriceCommand(_listing.Id.Value, _listing.Price.Amount), CancellationToken.None);

        _publisher.DidNotReceive().Publish(Arg.Any<ListingUpdated>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ChangePrice_PrecoInvalido_NaoPublica()
    {
        await PriceHandler.Handle(new ChangeListingPriceCommand(_listing.Id.Value, 0m), CancellationToken.None);

        _publisher.DidNotReceive().Publish(Arg.Any<ListingUpdated>());
    }

    [Fact]
    public async Task ChangeStock_QuantidadeNova_PublicaListingUpdatedComOEstoque()
    {
        await StockHandler.Handle(new ChangeListingStockCommand(_listing.Id.Value, 0), CancellationToken.None);

        _publisher.Received(1).Publish(Arg.Is<ListingUpdated>(e => e.Quantity == 0 && e.Revision == 2));
    }

    [Fact]
    public async Task ChangeStock_MesmaQuantidade_NaoPublicaNemSalva()
    {
        await StockHandler.Handle(new ChangeListingStockCommand(_listing.Id.Value, _listing.Quantity), CancellationToken.None);

        _publisher.DidNotReceive().Publish(Arg.Any<ListingUpdated>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }
}
