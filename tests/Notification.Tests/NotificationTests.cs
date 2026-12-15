using BuildingBlocks.Application;
using BuildingBlocks.Contracts.Ordering;
using BuildingBlocks.Contracts.Payment;
using BuildingBlocks.Contracts.Shipping;
using Notification.Application.UseCases;
using Notification.Domain.Notifications;
using NSubstitute;

namespace Notification.Tests;

public class NotificationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Customer = Guid.CreateVersion7();
    private static readonly Guid Order = Guid.Parse("0193b2a1-0000-7000-8000-0000abcdef12");

    [Fact]
    public void Create_SemCliente_Falha() =>
        Assert.Equal(
            NotificationErrors.InvalidNotification,
            CustomerNotification.Create(Guid.Empty, null, NotificationKind.OrderConfirmed, Order, "a", "b", Guid.CreateVersion7(), Now).Error);

    [Fact]
    public void Create_TextoLongo_Corta()
    {
        var notification = CustomerNotification.Create(
            Customer, " c@e.com ", NotificationKind.OrderCancelled, Order, "Assunto", new string('x', 2000), Guid.CreateVersion7(), Now).Value;

        Assert.Equal(CustomerNotification.MaxBodyLength, notification.Body.Length);
        Assert.EndsWith("…", notification.Body, StringComparison.Ordinal);
        Assert.Equal("c@e.com", notification.Email);
    }

    [Fact]
    public void Template_PedidoConfirmado_IdCurtoLojasETotal()
    {
        var items = new List<ConfirmedItem> { new(Guid.CreateVersion7(), Guid.CreateVersion7(), 1, 10m) };
        var order = new OrderConfirmed(
            Guid.CreateVersion7(),
            Now,
            Order,
            Customer,
            "c@e.com",
            [new ConfirmedSubOrder(Guid.CreateVersion7(), items, 15m, 25m), new ConfirmedSubOrder(Guid.CreateVersion7(), items, 0m, 1210.5m)],
            1235.5m,
            "BRL");

        var command = NotificationTemplates.From(order);

        Assert.Equal((NotificationKind.OrderConfirmed, "Pedido #ABCDEF12 confirmado"), (command.Kind, command.Subject));
        Assert.Contains("2 lojas, total de R$ 1.235,50", command.Body, StringComparison.Ordinal);
        Assert.Equal(order.EventId, command.MessageId);
    }

    [Fact]
    public void Template_PedidoCancelado_UsaAMensagemDoMotivo()
    {
        var command = NotificationTemplates.From(
            new OrderCancelled(Guid.CreateVersion7(), Now, Order, Customer, "c@e.com", "Payment.CardDeclined", "O cartão foi recusado."));

        Assert.Contains("foi cancelado: O cartão foi recusado.", command.Body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Ordering.ReservationTimeout", "")]
    [InlineData("", "")]
    public void Template_PedidoCanceladoSemMensagem_TextoGenericoSemCodigo(string reason, string message)
    {
        var command = NotificationTemplates.From(new OrderCancelled(Guid.CreateVersion7(), Now, Order, Customer, "c@e.com", reason, message));

        Assert.Contains("foi cancelado: não foi possível concluir a compra. Os itens", command.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("Ordering.", command.Body, StringComparison.Ordinal);
    }

    [Fact]
    public void Template_MensagemSemPonto_GanhaPonto()
    {
        var command = NotificationTemplates.From(new OrderCancelled(Guid.CreateVersion7(), Now, Order, Customer, "c@e.com", "x", "Sem estoque"));

        Assert.Contains("foi cancelado: Sem estoque. Os itens", command.Body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(NotificationKind.OrderConfirmed, "order_confirmed")]
    [InlineData(NotificationKind.OrderCancelled, "order_cancelled")]
    [InlineData(NotificationKind.PaymentRefunded, "payment_refunded")]
    [InlineData(NotificationKind.ShipmentShipped, "shipment_shipped")]
    public void Response_TipoEmSnakeCaseSemEmail(NotificationKind kind, string expected)
    {
        var notification = CustomerNotification.Create(Customer, "c@e.com", kind, Order, "Assunto", "Texto", Guid.CreateVersion7(), Now).Value;

        var response = NotificationResponse.From(notification);

        Assert.Equal((expected, Order), (response.Kind, response.OrderId));
        Assert.Null(typeof(NotificationResponse).GetProperty("Email"));
    }

    [Fact]
    public void Template_Estorno_SemEmail()
    {
        var command = NotificationTemplates.From(new PaymentRefunded(Guid.CreateVersion7(), Now, Order, Guid.CreateVersion7(), Customer, 99.9m, "BRL"));

        Assert.Null(command.Email);
        Assert.Contains("Estornamos R$ 99,90", command.Body, StringComparison.Ordinal);
    }

    [Fact]
    public void Template_Despacho_TrazORastreio()
    {
        var command = NotificationTemplates.From(
            new ShipmentShipped(Guid.CreateVersion7(), Now, Guid.CreateVersion7(), Order, Guid.CreateVersion7(), Customer, "c@e.com", "BR123"));

        Assert.Equal(NotificationKind.ShipmentShipped, command.Kind);
        Assert.Contains("Código de rastreio: BR123.", command.Body, StringComparison.Ordinal);
    }

    public class Handlers
    {
        private readonly INotificationRepository _notifications = Substitute.For<INotificationRepository>();
        private readonly INotificationChannel _channel = Substitute.For<INotificationChannel>();
        private readonly IInbox _inbox = Substitute.For<IInbox>();
        private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
        private readonly TimeProvider _clock = Substitute.For<TimeProvider>();

        public Handlers() => _clock.GetUtcNow().Returns(Now);

        private NotifyCustomerHandler Notify() => new(_notifications, _channel, _inbox, _unitOfWork, _clock);

        private static NotifyCustomerCommand Command(Guid? message = null) =>
            new(message ?? Guid.CreateVersion7(), NotificationKind.OrderConfirmed, Customer, "c@e.com", Order, "Assunto", "Texto");

        [Fact]
        public async Task Notify_EventoNovo_GravaEEntrega()
        {
            var command = Command();

            var result = await Notify().Handle(command, TestContext.Current.CancellationToken);

            Assert.True(result.IsSuccess);
            _notifications.Received(1).Add(Arg.Is<CustomerNotification>(n => n.SourceEventId == command.MessageId && n.CustomerId == Customer));
            _inbox.Received(1).MarkProcessed(command.MessageId, "notification.order-confirmed");
            Received.InOrder(() =>
            {
                _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>());
                _channel.Deliver(Arg.Any<CustomerNotification>());
            });
        }

        [Fact]
        public async Task Notify_MensagemRepetida_Ignora()
        {
            var message = Guid.CreateVersion7();
            _inbox.HasProcessedAsync(message, "notification.order-confirmed", Arg.Any<CancellationToken>()).Returns(true);

            await Notify().Handle(Command(message), TestContext.Current.CancellationToken);

            _notifications.DidNotReceiveWithAnyArgs().Add(default!);
            _channel.DidNotReceiveWithAnyArgs().Deliver(default!);
        }

        [Fact]
        public async Task Notify_EventoSemCliente_VaiParaADeadLetter()
        {
            var result = await Notify().Handle(Command() with { CustomerId = Guid.Empty }, TestContext.Current.CancellationToken);

            Assert.Equal(NotificationErrors.InvalidNotification, result.Error);
            _channel.DidNotReceiveWithAnyArgs().Deliver(default!);
        }

        [Theory]
        [InlineData(NotificationKind.OrderConfirmed, "notification.order-confirmed")]
        [InlineData(NotificationKind.OrderCancelled, "notification.order-cancelled")]
        [InlineData(NotificationKind.PaymentRefunded, "notification.payment-refunded")]
        [InlineData(NotificationKind.ShipmentShipped, "notification.shipment-shipped")]
        public void Consumer_UmPorTipoDeEvento(NotificationKind kind, string consumer) =>
            Assert.Equal(consumer, NotifyCustomerHandler.Consumer(kind));

        private ListMyNotificationsHandler List()
        {
            _notifications.ListByCustomerAsync(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(new PagedResult<CustomerNotification>([], 1, 20, 0));
            return new ListMyNotificationsHandler(_notifications);
        }

        [Fact]
        public async Task List_ClientePedindoOutro_VeSoOsSeus()
        {
            await List().Handle(new ListMyNotificationsQuery(new Actor(Customer, false), Guid.CreateVersion7()), TestContext.Current.CancellationToken);

            await _notifications.Received(1).ListByCustomerAsync(Customer, 1, 20, Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task List_AdminComCliente_VeOsDoCliente()
        {
            await List().Handle(new ListMyNotificationsQuery(new Actor(Guid.CreateVersion7(), true), Customer), TestContext.Current.CancellationToken);

            await _notifications.Received(1).ListByCustomerAsync(Customer, 1, 20, Arg.Any<CancellationToken>());
        }

        [Theory]
        [InlineData(0, 20)]
        [InlineData(1, 51)]
        [InlineData(10_001, 20)]
        public async Task List_PaginaInvalida_Falha(int page, int pageSize)
        {
            var result = await List().Handle(new ListMyNotificationsQuery(new Actor(Customer, false), null, page, pageSize), TestContext.Current.CancellationToken);

            Assert.Equal(NotificationErrors.InvalidPage, result.Error);
        }

        [Fact]
        public async Task List_TamanhoNoLimite_Aceita()
        {
            var result = await List().Handle(new ListMyNotificationsQuery(new Actor(Customer, false), null, 1, 50), TestContext.Current.CancellationToken);

            Assert.True(result.IsSuccess);
        }
    }
}
