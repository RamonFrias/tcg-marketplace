using BuildingBlocks.Application;
using BuildingBlocks.Contracts.Ordering;
using BuildingBlocks.Contracts.Payment;
using NSubstitute;
using Ordering.Application.UseCases.Orders;
using Ordering.Domain.Orders;

namespace Ordering.Tests;

public class OrderTests
{
    internal static readonly DateTimeOffset Now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
    internal static readonly Guid Customer = Guid.CreateVersion7();
    internal static readonly Guid ShopA = Guid.CreateVersion7();
    internal static readonly Guid ShopB = Guid.CreateVersion7();

    /// <summary>Duas lojas: A com 2 × 10 + frete 15, B com 1 × 30 + frete 15. Total 80.</summary>
    internal static PlaceOrderData Data(Guid? orderId = null, decimal total = 80m, string method = "pix") => new(
        orderId ?? Guid.CreateVersion7(),
        Customer,
        " cliente@tcg.test ",
        method,
        [(Guid.CreateVersion7(), ShopA, Guid.CreateVersion7(), 2, 10m), (Guid.CreateVersion7(), ShopB, Guid.CreateVersion7(), 1, 30m)],
        [(ShopA, 15m), (ShopB, 15m)],
        total,
        "BRL");

    internal static Order Placed(Guid? orderId = null) => Order.Place(Data(orderId), Now).Value;

    [Fact]
    public void Place_CheckoutValido_PedidoPendenteComSubpedidos()
    {
        var order = Placed();

        Assert.Equal((OrderStatus.Pending, 80m, "cliente@tcg.test"), (order.Status, order.Total.Amount, order.CustomerEmail));
        var a = order.SubOrders.Single(sub => sub.ShopId == ShopA);
        Assert.Equal((15m, 35m), (a.ShippingFee.Amount, a.Total.Amount));
        Assert.Equal(45m, order.SubOrders.Single(sub => sub.ShopId == ShopB).Total.Amount);
    }

    [Fact]
    public void Place_TotalNaoBate_Recusa() =>
        Assert.Equal(OrderErrors.TotalMismatch, Order.Place(Data(total: 79.99m), Now).Error);

    [Fact]
    public void Place_FormaDePagamentoDesconhecida_Recusa() =>
        Assert.Equal(OrderErrors.InvalidCheckout, Order.Place(Data(method: "boleto"), Now).Error);

    [Fact]
    public void Place_LojaSemFrete_Recusa()
    {
        var data = Data() with { Shipping = [(ShopA, 15m)] };

        Assert.Equal(OrderErrors.InvalidCheckout, Order.Place(data, Now).Error);
    }

    [Fact]
    public void Place_OfertaRepetida_Recusa()
    {
        var listing = Guid.CreateVersion7();
        var data = Data(total: 35m) with
        {
            Items = [(listing, ShopA, Guid.CreateVersion7(), 1, 10m), (listing, ShopA, Guid.CreateVersion7(), 1, 10m)],
            Shipping = [(ShopA, 15m)],
        };

        Assert.Equal(OrderErrors.InvalidCheckout, Order.Place(data, Now).Error);
    }

    [Fact]
    public void Confirm_SemReserva_NaoConfirma()
    {
        var order = Placed();

        Assert.False(order.Confirm(Guid.CreateVersion7(), "AUTH-1", Now));
        Assert.Equal(OrderStatus.Pending, order.Status);
    }

    [Fact]
    public void Saga_CaminhoFeliz_CadaPassoMudaUmaVez()
    {
        var order = Placed();

        Assert.True(order.MarkStockReserved(Now.AddMinutes(20), Now));
        Assert.False(order.MarkStockReserved(Now.AddMinutes(30), Now));
        Assert.True(order.Confirm(Guid.CreateVersion7(), "AUTH-1", Now));
        Assert.False(order.Cancel("Payment.Late", "tarde", Now));
        Assert.Equal((OrderStatus.Confirmed, Now.AddMinutes(20)), (order.Status, order.StockReservedUntil));
    }

    [Fact]
    public void Cancel_Pendente_GuardaOMotivoEUmaVezSo()
    {
        var order = Placed();

        Assert.True(order.Cancel("Inventory.InsufficientStock", "faltou", Now));
        Assert.False(order.Cancel("Ordering.Timeout", "x", Now));
        Assert.False(order.MarkStockReserved(Now, Now));
        Assert.Equal((OrderStatus.Cancelled, "Inventory.InsufficientStock"), (order.Status, order.CancelReason));
    }

    public class Handlers
    {
        private readonly IOrderRepository _orders = Substitute.For<IOrderRepository>();
        private readonly IInbox _inbox = Substitute.For<IInbox>();
        private readonly IIntegrationEventPublisher _publisher = Substitute.For<IIntegrationEventPublisher>();
        private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
        private readonly TimeProvider _clock = Substitute.For<TimeProvider>();

        public Handlers() => _clock.GetUtcNow().Returns(Now);

        private Order Existing()
        {
            var order = Placed();
            _orders.FindAsync(order.Id.Value, Arg.Any<CancellationToken>()).Returns(order);
            return order;
        }

        [Fact]
        public async Task PlaceOrder_Novo_GravaEMarcaNoInbox()
        {
            var command = new PlaceOrderCommand(Guid.CreateVersion7(), Data());

            var result = await new PlaceOrderHandler(_orders, _inbox, _unitOfWork, _clock).Handle(command, TestContext.Current.CancellationToken);

            Assert.True(result.IsSuccess);
            _orders.Received(1).Add(Arg.Is<Order>(o => o.Id.Value == command.Data.OrderId));
            _inbox.Received(1).MarkProcessed(command.MessageId, PlaceOrderHandler.Consumer);
        }

        [Fact]
        public async Task PlaceOrder_PedidoJaExiste_NaoAbreOutro()
        {
            var order = Existing();

            var result = await new PlaceOrderHandler(_orders, _inbox, _unitOfWork, _clock)
                .Handle(new PlaceOrderCommand(Guid.CreateVersion7(), Data(order.Id.Value)), TestContext.Current.CancellationToken);

            Assert.True(result.IsSuccess);
            _orders.DidNotReceiveWithAnyArgs().Add(default!);
        }

        [Fact]
        public async Task PlaceOrder_Invalido_FalhaSemGravar()
        {
            var result = await new PlaceOrderHandler(_orders, _inbox, _unitOfWork, _clock)
                .Handle(new PlaceOrderCommand(Guid.CreateVersion7(), Data(total: 1m)), TestContext.Current.CancellationToken);

            Assert.Equal(OrderErrors.TotalMismatch, result.Error);
            await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task RequestStock_Pendente_PublicaOsItensComOPreco()
        {
            var order = Existing();

            await new RequestStockReservationHandler(_orders, _publisher, _unitOfWork, _clock)
                .Handle(new RequestStockReservationCommand(order.Id.Value), TestContext.Current.CancellationToken);

            _publisher.Received(1).Publish(Arg.Is<StockReservationRequested>(e =>
                e.OrderId == order.Id.Value && e.Items.Count == 2 && e.Items.Sum(i => i.UnitPrice * i.Quantity) == 50m));
        }

        [Fact]
        public async Task RequestStock_JaReservado_NaoPedeDeNovo()
        {
            var order = Existing();
            order.MarkStockReserved(Now.AddMinutes(20), Now);

            await new RequestStockReservationHandler(_orders, _publisher, _unitOfWork, _clock)
                .Handle(new RequestStockReservationCommand(order.Id.Value), TestContext.Current.CancellationToken);

            _publisher.DidNotReceiveWithAnyArgs().Publish(default!);
        }

        [Fact]
        public async Task RequestPayment_SoDepoisDaReserva()
        {
            var order = Existing();
            var handler = new RequestPaymentHandler(_orders, _publisher, _unitOfWork, _clock);

            await handler.Handle(new RequestPaymentCommand(order.Id.Value, null), TestContext.Current.CancellationToken);
            _publisher.DidNotReceiveWithAnyArgs().Publish(default!);

            order.MarkStockReserved(Now.AddMinutes(20), Now);
            await handler.Handle(new RequestPaymentCommand(order.Id.Value, null), TestContext.Current.CancellationToken);
            _publisher.Received(1).Publish(Arg.Is<PaymentRequested>(e => e.Amount == 80m && e.Method == "pix" && e.CustomerId == Customer));
        }

        [Fact]
        public async Task Confirm_Repetido_PublicaUmaVez()
        {
            var order = Existing();
            order.MarkStockReserved(Now.AddMinutes(20), Now);
            var handler = new ConfirmOrderHandler(_orders, _publisher, _unitOfWork, _clock);
            var command = new ConfirmOrderCommand(order.Id.Value, Guid.CreateVersion7(), "AUTH-1");

            await handler.Handle(command, TestContext.Current.CancellationToken);
            await handler.Handle(command, TestContext.Current.CancellationToken);

            _publisher.Received(1).Publish(Arg.Is<OrderConfirmed>(e => e.SubOrders.Count == 2 && e.Total == 80m && e.CustomerEmail == "cliente@tcg.test"));
        }

        [Fact]
        public async Task Cancel_Repetido_PublicaUmaVez()
        {
            var order = Existing();
            var handler = new CancelOrderHandler(_orders, _publisher, _unitOfWork, _clock);
            var command = new CancelOrderCommand(order.Id.Value, "Payment.CardDeclined", "recusado");

            await handler.Handle(command, TestContext.Current.CancellationToken);
            await handler.Handle(command, TestContext.Current.CancellationToken);

            _publisher.Received(1).Publish(Arg.Is<OrderCancelled>(e => e.Reason == "Payment.CardDeclined" && e.CustomerId == Customer));
        }

        [Fact]
        public async Task Passos_PedidoInexistente_Falham()
        {
            var result = await new CancelOrderHandler(_orders, _publisher, _unitOfWork, _clock)
                .Handle(new CancelOrderCommand(Guid.CreateVersion7(), "x", "y"), TestContext.Current.CancellationToken);

            Assert.Equal(OrderErrors.NotFound, result.Error);
        }

        [Fact]
        public async Task GetOrder_SoODonoOuAdmin()
        {
            var order = Existing();
            var handler = new GetOrderHandler(_orders);

            var own = await handler.Handle(new GetOrderQuery(order.Id.Value, new Actor(Customer, false)), TestContext.Current.CancellationToken);
            var other = await handler.Handle(new GetOrderQuery(order.Id.Value, new Actor(Guid.CreateVersion7(), false)), TestContext.Current.CancellationToken);
            var admin = await handler.Handle(new GetOrderQuery(order.Id.Value, new Actor(Guid.CreateVersion7(), true)), TestContext.Current.CancellationToken);

            Assert.Equal(("pending", 2), (own.Value.Status, own.Value.SubOrders.Count));
            Assert.Equal(OrderErrors.NotFound, other.Error);
            Assert.True(admin.IsSuccess);
        }
    }
}
