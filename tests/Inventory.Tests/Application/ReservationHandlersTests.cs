using BuildingBlocks.Application;
using BuildingBlocks.Contracts.Inventory;
using BuildingBlocks.SharedKernel;
using Inventory.Application.Abstractions;
using Inventory.Application.UseCases.Reservations;
using Inventory.Domain.Listings;
using Inventory.Domain.Reservations;
using Inventory.Tests.Domain;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Inventory.Tests.Application;

public class ReservationHandlersTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    private readonly IStockReservationRepository _reservations = Substitute.For<IStockReservationRepository>();
    private readonly IListingRepository _listings = Substitute.For<IListingRepository>();
    private readonly IInbox _inbox = Substitute.For<IInbox>();
    private readonly IIntegrationEventPublisher _publisher = Substitute.For<IIntegrationEventPublisher>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly TimeProvider _clock = Substitute.For<TimeProvider>();
    private readonly Guid _order = Guid.CreateVersion7();
    private readonly Listing _a = ListingTests.Create(price: Money.Brl(10m), quantity: 3).Value;
    private readonly Listing _b = ListingTests.Create(cardId: Guid.CreateVersion7(), price: Money.Brl(20m), quantity: 1).Value;

    public ReservationHandlersTests()
    {
        _clock.GetUtcNow().Returns(Now);
        _listings.GetManyAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call => (IReadOnlyDictionary<Guid, Listing>)new[] { _a, _b }
                .Where(listing => call.Arg<IReadOnlyCollection<Guid>>().Contains(listing.Id.Value))
                .ToDictionary(listing => listing.Id.Value));
    }

    public static TheoryData<int, bool> InvalidRequests() => new() { { 0, false }, { 1, true }, { -1, false } };

    private ReserveStockHandler Reserve() => new(_reservations, _listings, _inbox, _publisher, _unitOfWork, _clock);

    private ReleaseReservationHandler Release() => new(_reservations, _listings, _inbox, _publisher, _unitOfWork, _clock);

    private CommitReservationHandler Commit() => new(_reservations, _inbox, _unitOfWork, _clock);

    private ExpireReservationsHandler Expire() => new(_reservations, _listings, _publisher, _unitOfWork, _clock);

    private ReserveStockCommand Request(params ReserveStockItem[] items) => new(Guid.CreateVersion7(), _order, items);

    private ReserveStockItem ItemA(int quantity = 2, decimal price = 10m) => new(_a.Id.Value, quantity, price);

    private ReserveStockItem ItemB(int quantity = 1, decimal price = 20m) => new(_b.Id.Value, quantity, price);

    private StockReservation ActiveOnA(int quantity, DateTimeOffset at) => StockReservation.Reserve(_order, [(_a.Id.Value, quantity)], at);

    private StockReservation? Added() =>
        _reservations.ReceivedCalls()
            .Where(call => call.GetMethodInfo().Name == nameof(IStockReservationRepository.Add))
            .Select(call => (StockReservation)call.GetArguments()[0]!)
            .SingleOrDefault();

    [Fact]
    public async Task Reserve_TudoDisponivel_ReservaTudoEPublica()
    {
        var command = Request(ItemA(), ItemB());

        var result = await Reserve().Handle(command, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal((1, 0), (_a.Quantity, _b.Quantity));
        Assert.Equal(ReservationStatus.Active, Added()!.Status);
        _publisher.Received(1).Publish(Arg.Is<StockReserved>(e => e.OrderId == _order && e.ExpiresAt == Now.AddMinutes(20)));
        _publisher.Received(2).Publish(Arg.Any<ListingUpdated>());
        _inbox.Received(1).MarkProcessed(command.MessageId, ReserveStockHandler.Consumer);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Reserve_UmaSemEstoque_NaoReservaNenhuma()
    {
        await Reserve().Handle(Request(ItemA(), ItemB(quantity: 2)), TestContext.Current.CancellationToken);

        Assert.Equal((3, 1), (_a.Quantity, _b.Quantity));
        Assert.Equal(ReservationStatus.Rejected, Added()!.Status);
        _publisher.Received(1).Publish(Arg.Is<StockReservationRejected>(e =>
            e.Reason == "Inventory.InsufficientStock" && e.ListingIds.Single() == _b.Id.Value));
        _publisher.DidNotReceive().Publish(Arg.Any<ListingUpdated>());
    }

    [Fact]
    public async Task Reserve_PrecoMudou_Recusa()
    {
        await Reserve().Handle(Request(ItemA(price: 9.99m)), TestContext.Current.CancellationToken);

        Assert.Equal(3, _a.Quantity);
        _publisher.Received(1).Publish(Arg.Is<StockReservationRejected>(e => e.Reason == "Inventory.PriceChanged"));
    }

    [Fact]
    public async Task Reserve_OfertaInexistente_Recusa()
    {
        var ghost = Guid.CreateVersion7();

        await Reserve().Handle(Request(ItemA(), new ReserveStockItem(ghost, 1, 5m)), TestContext.Current.CancellationToken);

        _publisher.Received(1).Publish(Arg.Is<StockReservationRejected>(e =>
            e.Reason == "Inventory.ListingNotFound" && e.ListingIds.Single() == ghost));
    }

    [Theory]
    [MemberData(nameof(InvalidRequests))]
    public async Task Reserve_PedidoInvalido_RecusaSemConsultarOfertas(int quantity, bool duplicated)
    {
        var items = duplicated ? new[] { ItemA(1), ItemA(1) } : [ItemA(quantity)];

        await Reserve().Handle(Request(items), TestContext.Current.CancellationToken);

        _publisher.Received(1).Publish(Arg.Is<StockReservationRejected>(e => e.Reason == "Inventory.InvalidReservation"));
        await _listings.DidNotReceiveWithAnyArgs().GetManyAsync(default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Reserve_SemItens_Recusa()
    {
        await Reserve().Handle(Request(), TestContext.Current.CancellationToken);

        _publisher.Received(1).Publish(Arg.Is<StockReservationRejected>(e => e.Reason == "Inventory.InvalidReservation"));
    }

    [Fact]
    public async Task Reserve_PedidoJaReservado_RepublicaSemReservarDeNovo()
    {
        _reservations.FindAsync(_order, Arg.Any<CancellationToken>()).Returns(ActiveOnA(2, Now));

        await Reserve().Handle(Request(ItemA()), TestContext.Current.CancellationToken);

        Assert.Equal(3, _a.Quantity);
        Assert.Null(Added());
        _publisher.Received(1).Publish(Arg.Any<StockReserved>());
    }

    [Fact]
    public async Task Reserve_PedidoJaCancelado_Recusa()
    {
        _reservations.FindAsync(_order, Arg.Any<CancellationToken>())
            .Returns(StockReservation.Reject(_order, ReservationErrors.OrderCancelled, Now));

        await Reserve().Handle(Request(ItemA()), TestContext.Current.CancellationToken);

        Assert.Equal(3, _a.Quantity);
        _publisher.Received(1).Publish(Arg.Is<StockReservationRejected>(e => e.Reason == "Inventory.OrderCancelled"));
    }

    [Fact]
    public async Task Reserve_MensagemRepetida_NaoFazNada()
    {
        var command = Request(ItemA());
        _inbox.HasProcessedAsync(command.MessageId, ReserveStockHandler.Consumer, Arg.Any<CancellationToken>()).Returns(true);

        await Reserve().Handle(command, TestContext.Current.CancellationToken);

        Assert.Equal(3, _a.Quantity);
        _publisher.DidNotReceiveWithAnyArgs().Publish(default!);
    }

    [Fact]
    public async Task Reserve_ColisaoNoBanco_ExcecaoSobeParaReentregar()
    {
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new ConcurrencyConflictException("x", new InvalidOperationException()));

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() => Reserve().Handle(Request(ItemA()), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Reserve_SemPedido_Falha()
    {
        var result = await Reserve().Handle(new ReserveStockCommand(Guid.CreateVersion7(), Guid.Empty, [ItemA()]), TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task Commit_Ativa_Efetiva()
    {
        var reservation = ActiveOnA(2, Now);
        _reservations.FindAsync(_order, Arg.Any<CancellationToken>()).Returns(reservation);

        var result = await Commit().Handle(new CommitReservationCommand(Guid.CreateVersion7(), _order), TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(ReservationStatus.Committed, reservation.Status);
    }

    [Fact]
    public async Task Commit_ReservaJaDevolvida_FalhaParaADeadLetter()
    {
        var reservation = ActiveOnA(2, Now);
        reservation.Release(Now);
        _reservations.FindAsync(_order, Arg.Any<CancellationToken>()).Returns(reservation);

        var result = await Commit().Handle(new CommitReservationCommand(Guid.CreateVersion7(), _order), TestContext.Current.CancellationToken);

        Assert.Equal(ReservationErrors.ReservationReleased, result.Error);
    }

    [Fact]
    public async Task Commit_SemReserva_FalhaParaADeadLetter()
    {
        var result = await Commit().Handle(new CommitReservationCommand(Guid.CreateVersion7(), _order), TestContext.Current.CancellationToken);

        Assert.Equal(ReservationErrors.ReservationNotFound, result.Error);
    }

    [Fact]
    public async Task Commit_ReservaRecusada_FalhaParaADeadLetter()
    {
        _reservations.FindAsync(_order, Arg.Any<CancellationToken>())
            .Returns(StockReservation.Reject(_order, ReservationErrors.InsufficientStock, Now));

        var result = await Commit().Handle(new CommitReservationCommand(Guid.CreateVersion7(), _order), TestContext.Current.CancellationToken);

        Assert.Equal(ReservationErrors.ReservationRejected, result.Error);
    }

    [Fact]
    public async Task Commit_JaEfetivada_NaoFalha()
    {
        var reservation = ActiveOnA(2, Now);
        reservation.Commit(Now);
        _reservations.FindAsync(_order, Arg.Any<CancellationToken>()).Returns(reservation);

        var result = await Commit().Handle(new CommitReservationCommand(Guid.CreateVersion7(), _order), TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task Release_ReservaJaFechada_NaoDevolveDeNovo()
    {
        var committed = ActiveOnA(2, Now);
        committed.Commit(Now);
        _reservations.FindAsync(_order, Arg.Any<CancellationToken>()).Returns(committed);

        await Release().Handle(new ReleaseReservationCommand(Guid.CreateVersion7(), _order), TestContext.Current.CancellationToken);

        Assert.Equal(3, _a.Quantity);
        Assert.Null(Added());
        _publisher.DidNotReceive().Publish(Arg.Any<ListingUpdated>());
    }

    [Fact]
    public async Task Release_ColisaoNoBanco_ExcecaoSobeParaReentregar()
    {
        _reservations.FindAsync(_order, Arg.Any<CancellationToken>()).Returns(ActiveOnA(2, Now));
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new ConcurrencyConflictException("x", new InvalidOperationException()));

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            Release().Handle(new ReleaseReservationCommand(Guid.CreateVersion7(), _order), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Expire_SemVencidas_NaoSalva()
    {
        _reservations.FindExpiredAsync(Now, ExpireReservationsHandler.BatchSize, Arg.Any<CancellationToken>()).Returns([]);

        var result = await Expire().Handle(new ExpireReservationsCommand(), TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Outcome_EfetivadaVencidaEDevolvida()
    {
        var committed = ActiveOnA(1, Now);
        committed.Commit(Now);
        var released = ActiveOnA(1, Now);
        released.Release(Now);

        Assert.IsType<StockReserved>(ReservationIntegrationEvents.Outcome(committed, Now.AddHours(1)));
        Assert.Equal("Inventory.ReservationReleased", Assert.IsType<StockReservationRejected>(ReservationIntegrationEvents.Outcome(ActiveOnA(1, Now), Now.AddMinutes(20))).Reason);
        Assert.Equal("Inventory.ReservationReleased", Assert.IsType<StockReservationRejected>(ReservationIntegrationEvents.Outcome(released, Now)).Reason);
    }

    [Fact]
    public async Task Release_Ativa_DevolveOEstoque()
    {
        _a.Reserve(2, Now);
        _reservations.FindAsync(_order, Arg.Any<CancellationToken>()).Returns(ActiveOnA(2, Now));

        await Release().Handle(new ReleaseReservationCommand(Guid.CreateVersion7(), _order), TestContext.Current.CancellationToken);

        Assert.Equal(3, _a.Quantity);
        _publisher.Received(1).Publish(Arg.Is<ListingUpdated>(e => e.ListingId == _a.Id.Value && e.Quantity == 3));
    }

    [Fact]
    public async Task Release_SemReserva_RegistraCancelamentoParaBarrarReservaAtrasada()
    {
        await Release().Handle(new ReleaseReservationCommand(Guid.CreateVersion7(), _order), TestContext.Current.CancellationToken);

        var tombstone = Added()!;
        Assert.Equal(("Inventory.OrderCancelled", _order), (tombstone.RejectionReason, tombstone.OrderId));
    }

    [Fact]
    public async Task Expire_DevolveAsVencidas()
    {
        _a.Reserve(2, Now);
        var reservation = ActiveOnA(2, Now.AddMinutes(-21));
        _reservations.FindExpiredAsync(Now, ExpireReservationsHandler.BatchSize, Arg.Any<CancellationToken>()).Returns([reservation]);

        var result = await Expire().Handle(new ExpireReservationsCommand(), TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal((ReservationStatus.Released, 3), (reservation.Status, _a.Quantity));
    }

    [Fact]
    public async Task Expire_Conflito_FicaParaOProximoDisparo()
    {
        _reservations.FindExpiredAsync(Now, ExpireReservationsHandler.BatchSize, Arg.Any<CancellationToken>())
            .Returns([ActiveOnA(1, Now.AddMinutes(-21))]);
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new ConcurrencyConflictException("x", new InvalidOperationException()));

        var result = await Expire().Handle(new ExpireReservationsCommand(), TestContext.Current.CancellationToken);

        Assert.Equal(ListingErrors.ConcurrencyConflict, result.Error);
    }
}
