using BuildingBlocks.Application;
using BuildingBlocks.Contracts.Shipping;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shipping.Application.UseCases;
using Shipping.Domain.Shipping;

namespace Shipping.Tests;

public class ShippingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Shop = Guid.CreateVersion7();
    private static readonly Guid Owner = Guid.CreateVersion7();
    private static readonly Guid Customer = Guid.CreateVersion7();
    private static readonly Guid Order = Guid.CreateVersion7();

    private static Shipment NewShipment() =>
        Shipment.Create(Order, Shop, Customer, "cliente@exemplo.com", 2, 15m, Now).Value;

    [Fact]
    public void Register_LojaNova_FretePadrao()
    {
        var shop = ShopShipping.Register(Shop, Owner, Now);

        Assert.Equal((15m, "BRL", 0), (shop.Fee.Amount, shop.Fee.Currency, shop.Revision));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(500.01)]
    [InlineData(10.001)]
    public void SetFee_ForaDaFaixa_Falha(double fee)
    {
        var result = ShopShipping.Register(Shop, Owner, Now).SetFee((decimal)fee, Now);

        Assert.Equal(ShippingErrors.InvalidFee, result.Error);
    }

    [Fact]
    public void SetFee_Gratis_AceitaEIncrementaRevisao()
    {
        var shop = ShopShipping.Register(Shop, Owner, Now);

        Assert.True(shop.SetFee(0m, Now).Value);
        Assert.Equal((0m, 1), (shop.Fee.Amount, shop.Revision));
    }

    [Fact]
    public void SetFee_MesmoValor_NaoMuda()
    {
        var shop = ShopShipping.Register(Shop, Owner, Now);

        Assert.False(shop.SetFee(15m, Now).Value);
        Assert.Equal(0, shop.Revision);
    }

    [Fact]
    public void Create_SemEmail_Falha() =>
        Assert.Equal(ShippingErrors.InvalidShipment, Shipment.Create(Order, Shop, Customer, " ", 1, 15m, Now).Error);

    [Fact]
    public void Ship_UmaVez_GuardaRastreioEmMaiusculas()
    {
        var shipment = NewShipment();

        Assert.True(shipment.Ship(" br123 ", Now).IsSuccess);
        Assert.Equal((ShipmentStatus.Shipped, "BR123", (DateTimeOffset?)Now), (shipment.Status, shipment.TrackingCode, shipment.ShippedAt));
        Assert.Equal(ShippingErrors.AlreadyShipped, shipment.Ship("BR999", Now).Error);
    }

    [Fact]
    public void Ship_SemRastreio_Falha() =>
        Assert.Equal(ShippingErrors.InvalidTrackingCode, NewShipment().Ship("", Now).Error);

    public class Handlers
    {
        private readonly IShopShippingRepository _shops = Substitute.For<IShopShippingRepository>();
        private readonly IShipmentRepository _shipments = Substitute.For<IShipmentRepository>();
        private readonly IInbox _inbox = Substitute.For<IInbox>();
        private readonly IIntegrationEventPublisher _publisher = Substitute.For<IIntegrationEventPublisher>();
        private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
        private readonly TimeProvider _clock = Substitute.For<TimeProvider>();
        private readonly ShopShipping _shop = ShopShipping.Register(Shop, Owner, Now);

        public Handlers()
        {
            _clock.GetUtcNow().Returns(Now);
            _shops.FindAsync(Shop, Arg.Any<CancellationToken>()).Returns(_shop);
            _shipments.ListByOrderAsync(Order, Arg.Any<CancellationToken>()).Returns([]);
        }

        private SetShippingRateHandler SetRate() => new(_shops, _publisher, _unitOfWork, _clock);

        private ShipShipmentHandler Ship() => new(_shipments, _shops, _publisher, _unitOfWork, _clock);

        private CreateShipmentsHandler Create() => new(_shipments, _inbox, _unitOfWork, _clock);

        [Fact]
        public async Task RegisterShop_LojaNova_Adiciona()
        {
            var other = Guid.CreateVersion7();

            var result = await new RegisterShopHandler(_shops, _inbox, _unitOfWork, _clock)
                .Handle(new RegisterShopCommand(Guid.CreateVersion7(), other, Owner), TestContext.Current.CancellationToken);

            Assert.True(result.IsSuccess);
            _shops.Received(1).Add(Arg.Is<ShopShipping>(s => s.ShopId == other && s.OwnerId == Owner));
        }

        [Fact]
        public async Task SetRate_Dono_PublicaComARevisao()
        {
            var result = await SetRate().Handle(new SetShippingRateCommand(Shop, 9.9m, new Actor(Owner, false)), TestContext.Current.CancellationToken);

            Assert.True(result.IsSuccess);
            _publisher.Received(1).Publish(Arg.Is<ShippingRateChanged>(e => e.ShopId == Shop && e.Fee == 9.9m && e.Revision == 1));
        }

        [Fact]
        public async Task SetRate_OutroLojista_Proibido()
        {
            var result = await SetRate().Handle(
                new SetShippingRateCommand(Shop, 9.9m, new Actor(Guid.CreateVersion7(), false)),
                TestContext.Current.CancellationToken);

            Assert.Equal(ShippingErrors.NotShopOwner, result.Error);
            _publisher.DidNotReceiveWithAnyArgs().Publish(default!);
        }

        [Fact]
        public async Task SetRate_LojaDesconhecida_NaoEncontrada()
        {
            var result = await SetRate().Handle(
                new SetShippingRateCommand(Guid.CreateVersion7(), 9.9m, new Actor(Owner, true)),
                TestContext.Current.CancellationToken);

            Assert.Equal(ShippingErrors.UnknownShop, result.Error);
        }

        [Fact]
        public async Task SetRate_Concorrencia_Conflito()
        {
            _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
                .ThrowsAsync(new ConcurrencyConflictException("x", new InvalidOperationException()));

            var result = await SetRate().Handle(new SetShippingRateCommand(Shop, 9.9m, new Actor(Owner, false)), TestContext.Current.CancellationToken);

            Assert.Equal(ShippingErrors.ConcurrentChange, result.Error);
        }

        [Fact]
        public async Task CreateShipments_UmPorLoja_SemRepetirOJaCriado()
        {
            var other = Guid.CreateVersion7();
            _shipments.ListByOrderAsync(Order, Arg.Any<CancellationToken>()).Returns([NewShipment()]);
            var command = new CreateShipmentsCommand(
                Guid.CreateVersion7(),
                Order,
                Customer,
                "cliente@exemplo.com",
                [new ConfirmedShop(Shop, 2, 15m), new ConfirmedShop(other, 1, 0m)]);

            var result = await Create().Handle(command, TestContext.Current.CancellationToken);

            Assert.True(result.IsSuccess);
            _shipments.Received(1).Add(Arg.Is<Shipment>(s => s.ShopId == other && s.Fee.Amount == 0m));
            _shipments.DidNotReceive().Add(Arg.Is<Shipment>(s => s.ShopId == Shop));
        }

        [Fact]
        public async Task CreateShipments_SubpedidoInvalido_NaoCriaNenhum()
        {
            var command = new CreateShipmentsCommand(
                Guid.CreateVersion7(),
                Order,
                Customer,
                "cliente@exemplo.com",
                [new ConfirmedShop(Guid.CreateVersion7(), 1, 15m), new ConfirmedShop(Shop, 0, 15m)]);

            var result = await Create().Handle(command, TestContext.Current.CancellationToken);

            Assert.Equal(ShippingErrors.InvalidShipment, result.Error);
            _shipments.DidNotReceiveWithAnyArgs().Add(default!);
        }

        [Fact]
        public async Task CreateShipments_MensagemRepetida_Ignora()
        {
            var message = Guid.CreateVersion7();
            _inbox.HasProcessedAsync(message, CreateShipmentsHandler.Consumer, Arg.Any<CancellationToken>()).Returns(true);

            await Create().Handle(
                new CreateShipmentsCommand(message, Order, Customer, "c@e.com", [new ConfirmedShop(Shop, 1, 15m)]),
                TestContext.Current.CancellationToken);

            _shipments.DidNotReceiveWithAnyArgs().Add(default!);
        }

        [Fact]
        public async Task Ship_Dono_PublicaShipmentShipped()
        {
            var shipment = NewShipment();
            _shipments.FindAsync(shipment.Id.Value, Arg.Any<CancellationToken>()).Returns(shipment);

            var result = await Ship().Handle(new ShipShipmentCommand(shipment.Id.Value, "BR123", new Actor(Owner, false)), TestContext.Current.CancellationToken);

            Assert.True(result.IsSuccess);
            _publisher.Received(1).Publish(Arg.Is<ShipmentShipped>(e =>
                e.OrderId == Order && e.TrackingCode == "BR123" && e.CustomerEmail == "cliente@exemplo.com"));
        }

        [Fact]
        public async Task Ship_OutroLojista_NaoEncontrado()
        {
            var shipment = NewShipment();
            _shipments.FindAsync(shipment.Id.Value, Arg.Any<CancellationToken>()).Returns(shipment);

            var result = await Ship().Handle(
                new ShipShipmentCommand(shipment.Id.Value, "BR123", new Actor(Customer, false)),
                TestContext.Current.CancellationToken);

            Assert.Equal(ShippingErrors.ShipmentNotFound, result.Error);
            Assert.Equal(ShipmentStatus.AwaitingShipment, shipment.Status);
        }

        private Shipment Stored()
        {
            var shipment = NewShipment();
            _shipments.FindAsync(shipment.Id.Value, Arg.Any<CancellationToken>()).Returns(shipment);
            return shipment;
        }

        [Fact]
        public async Task Ship_DuasVezes_PublicaUmaSo()
        {
            var shipment = Stored();
            var command = new ShipShipmentCommand(shipment.Id.Value, "BR123", new Actor(Owner, false));

            await Ship().Handle(command, TestContext.Current.CancellationToken);
            var again = await Ship().Handle(command, TestContext.Current.CancellationToken);

            Assert.Equal(ShippingErrors.AlreadyShipped, again.Error);
            _publisher.Received(1).Publish(Arg.Any<ShipmentShipped>());
        }

        [Fact]
        public async Task Ship_Admin_Despacha()
        {
            var shipment = Stored();

            var result = await Ship().Handle(new ShipShipmentCommand(shipment.Id.Value, "BR123", new Actor(Guid.CreateVersion7(), true)), TestContext.Current.CancellationToken);

            Assert.True(result.IsSuccess);
        }

        [Fact]
        public async Task Ship_LojaSemDono_SoAdmin()
        {
            var shipment = Stored();
            _shops.FindAsync(Shop, Arg.Any<CancellationToken>()).Returns(ShopShipping.Register(Shop, null, Now));

            var seller = await Ship().Handle(new ShipShipmentCommand(shipment.Id.Value, "BR123", new Actor(Owner, false)), TestContext.Current.CancellationToken);
            var admin = await Ship().Handle(new ShipShipmentCommand(shipment.Id.Value, "BR123", new Actor(Owner, true)), TestContext.Current.CancellationToken);

            Assert.Equal(ShippingErrors.ShipmentNotFound, seller.Error);
            Assert.True(admin.IsSuccess);
        }

        [Fact]
        public async Task Ship_EnvioInexistente_NaoEncontrado()
        {
            var result = await Ship().Handle(new ShipShipmentCommand(Guid.CreateVersion7(), "BR123", new Actor(Owner, true)), TestContext.Current.CancellationToken);

            Assert.Equal(ShippingErrors.ShipmentNotFound, result.Error);
        }

        [Fact]
        public async Task Ship_Concorrencia_Conflito()
        {
            var shipment = Stored();
            _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
                .ThrowsAsync(new ConcurrencyConflictException("x", new InvalidOperationException()));

            var result = await Ship().Handle(new ShipShipmentCommand(shipment.Id.Value, "BR123", new Actor(Owner, false)), TestContext.Current.CancellationToken);

            Assert.Equal(ShippingErrors.ConcurrentChange, result.Error);
        }

        [Fact]
        public async Task SetRate_Admin_Muda()
        {
            var result = await SetRate().Handle(new SetShippingRateCommand(Shop, 0m, new Actor(Guid.CreateVersion7(), true)), TestContext.Current.CancellationToken);

            Assert.True(result.IsSuccess);
            Assert.Equal(0m, _shop.Fee.Amount);
        }

        [Fact]
        public async Task RegisterShop_Repetido_AtualizaODonoSemApagar()
        {
            var handler = new RegisterShopHandler(_shops, _inbox, _unitOfWork, _clock);
            var newOwner = Guid.CreateVersion7();

            await handler.Handle(new RegisterShopCommand(Guid.CreateVersion7(), Shop, newOwner), TestContext.Current.CancellationToken);
            await handler.Handle(new RegisterShopCommand(Guid.CreateVersion7(), Shop, null), TestContext.Current.CancellationToken);

            Assert.Equal(newOwner, _shop.OwnerId);
            _shops.DidNotReceiveWithAnyArgs().Add(default!);
        }

        [Fact]
        public async Task CreateShipments_MesmaLojaDuasVezes_NaoCriaNenhum()
        {
            var command = new CreateShipmentsCommand(
                Guid.CreateVersion7(),
                Order,
                Customer,
                "cliente@exemplo.com",
                [new ConfirmedShop(Shop, 1, 15m), new ConfirmedShop(Shop, 2, 15m)]);

            var result = await Create().Handle(command, TestContext.Current.CancellationToken);

            Assert.Equal(ShippingErrors.InvalidShipment, result.Error);
            _shipments.DidNotReceiveWithAnyArgs().Add(default!);
        }

        [Fact]
        public async Task ListOrderShipments_OutroCliente_NaoVe()
        {
            _shipments.ListByOrderAsync(Order, Arg.Any<CancellationToken>()).Returns([NewShipment()]);
            var handler = new ListOrderShipmentsHandler(_shipments);

            var own = await handler.Handle(new ListOrderShipmentsQuery(Order, new Actor(Customer, false)), TestContext.Current.CancellationToken);
            var other = await handler.Handle(new ListOrderShipmentsQuery(Order, new Actor(Owner, false)), TestContext.Current.CancellationToken);

            Assert.Single(own.Value);
            Assert.Empty(other.Value);
        }

        [Fact]
        public async Task ListShopShipments_StatusInvalido_Falha()
        {
            var result = await new ListShopShipmentsHandler(_shipments, _shops)
                .Handle(new ListShopShipmentsQuery(Shop, new Actor(Owner, false), "perdido"), TestContext.Current.CancellationToken);

            Assert.Equal("Shipping.InvalidStatus", result.Error.Code);
        }
    }
}
