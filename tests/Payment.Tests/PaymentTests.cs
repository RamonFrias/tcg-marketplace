using BuildingBlocks.Application;
using BuildingBlocks.Contracts;
using BuildingBlocks.Contracts.Payment;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Payment.Application.UseCases.Payments;
using Payment.Domain.Payments;

namespace Payment.Tests;

public class PaymentTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Order = Guid.CreateVersion7();
    private static readonly Guid Customer = Guid.CreateVersion7();

    private static OrderPayment Process(decimal amount = 100m, string method = "card", string? token = "tok_ok", string currency = "BRL") =>
        OrderPayment.Process(Order, Customer, amount, currency, method, token, Now);

    [Fact]
    public void Process_Pix_Aprova()
    {
        var payment = Process(method: "pix", token: null);

        Assert.Equal(PaymentStatus.Approved, payment.Status);
        Assert.StartsWith("PIX-", payment.AuthorizationCode, StringComparison.Ordinal);
    }

    [Fact]
    public void Process_CartaoComTokenComum_Aprova()
    {
        var payment = Process();

        Assert.Equal((PaymentStatus.Approved, PaymentMethod.Card, 100m), (payment.Status, payment.Method, payment.Amount.Amount));
        Assert.StartsWith("AUTH-", payment.AuthorizationCode, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(SimulatedGateway.DeclinedToken, "Payment.CardDeclined")]
    [InlineData(SimulatedGateway.InsufficientFundsToken, "Payment.InsufficientFunds")]
    [InlineData(null, "Payment.CardTokenRequired")]
    [InlineData("  ", "Payment.CardTokenRequired")]
    public void Process_CartaoRecusado_GuardaOMotivo(string? token, string reason)
    {
        var payment = Process(token: token);

        Assert.Equal((PaymentStatus.Declined, reason), (payment.Status, payment.DeclineReason));
        Assert.Null(payment.AuthorizationCode);
    }

    [Fact]
    public void Process_CartaoAcimaDoLimite_Recusa()
    {
        Assert.Equal("Payment.LimitExceeded", Process(amount: SimulatedGateway.CardLimit.Amount + 0.01m).DeclineReason);
        Assert.Equal(PaymentStatus.Approved, Process(amount: SimulatedGateway.CardLimit.Amount).Status);
        Assert.Equal(PaymentStatus.Approved, Process(amount: 50_000m, method: "pix", token: null).Status);
    }

    [Theory]
    [InlineData(0, "BRL", "card", "Payment.InvalidAmount")]
    [InlineData(-1, "BRL", "card", "Payment.InvalidAmount")]
    [InlineData(10, "USD", "card", "Payment.InvalidAmount")]
    [InlineData(10, "BRL", "boleto", "Payment.InvalidMethod")]
    public void Process_PedidoInvalido_RecusaEmVezDeLancar(decimal amount, string currency, string method, string reason)
    {
        var payment = Process(amount: amount, currency: currency, method: method);

        Assert.Equal((PaymentStatus.Declined, reason), (payment.Status, payment.DeclineReason));
    }

    [Fact]
    public void Process_SemCliente_Recusa()
    {
        var payment = OrderPayment.Process(Order, Guid.Empty, 100m, "BRL", "pix", null, Now);

        Assert.Equal((PaymentStatus.Declined, "Payment.InvalidCustomer"), (payment.Status, payment.DeclineReason));
    }

    [Fact]
    public void Process_DoisPagamentos_CodigosDeAutorizacaoDiferentes()
    {
        var codes = Enumerable.Range(0, 50).Select(_ => Process().AuthorizationCode).ToHashSet();

        Assert.Equal(50, codes.Count);
    }

    [Fact]
    public void Outcome_NaoLevaOTokenDoCartao()
    {
        var json = IntegrationEventJson.Serialize(PaymentIntegrationEvents.Outcome(Process(token: "tok_segredo_123"), Now));

        Assert.DoesNotContain("tok_segredo_123", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Outcome_TraduzAprovadoERecusado()
    {
        var approved = Assert.IsType<PaymentApproved>(PaymentIntegrationEvents.Outcome(Process(), Now));
        var failed = Assert.IsType<PaymentFailed>(PaymentIntegrationEvents.Outcome(Process(token: SimulatedGateway.DeclinedToken), Now));

        Assert.Equal((Order, 100m, "card"), (approved.OrderId, approved.Amount, approved.Method));
        Assert.Equal((Order, "Payment.CardDeclined"), (failed.OrderId, failed.Reason));
        Assert.Contains("\"orderId\"", IntegrationEventJson.Serialize(failed), StringComparison.Ordinal);
    }

    public class Handlers
    {
        private readonly IPaymentRepository _payments = Substitute.For<IPaymentRepository>();
        private readonly IInbox _inbox = Substitute.For<IInbox>();
        private readonly IIntegrationEventPublisher _publisher = Substitute.For<IIntegrationEventPublisher>();
        private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
        private readonly TimeProvider _clock = Substitute.For<TimeProvider>();

        public Handlers() => _clock.GetUtcNow().Returns(Now);

        private ProcessPaymentHandler Handler() => new(_payments, _inbox, _publisher, _unitOfWork, _clock);

        private static ProcessPaymentCommand Command(string? token = "tok_ok") =>
            new(Guid.CreateVersion7(), Order, Customer, 100m, "BRL", "card", token);

        [Fact]
        public async Task ProcessPayment_Novo_CobraPublicaEMarcaNoInbox()
        {
            var command = Command();

            var result = await Handler().Handle(command, TestContext.Current.CancellationToken);

            Assert.True(result.IsSuccess);
            _payments.Received(1).Add(Arg.Is<OrderPayment>(p => p.OrderId == Order && p.Status == PaymentStatus.Approved));
            _publisher.Received(1).Publish(Arg.Is<PaymentApproved>(e => e.OrderId == Order));
            _inbox.Received(1).MarkProcessed(command.MessageId, ProcessPaymentHandler.Consumer);
            await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task ProcessPayment_MensagemRepetida_NaoFazNada()
        {
            var command = Command();
            _inbox.HasProcessedAsync(command.MessageId, ProcessPaymentHandler.Consumer, Arg.Any<CancellationToken>()).Returns(true);

            await Handler().Handle(command, TestContext.Current.CancellationToken);

            _payments.DidNotReceiveWithAnyArgs().Add(default!);
            _publisher.DidNotReceiveWithAnyArgs().Publish(default!);
        }

        [Fact]
        public async Task ProcessPayment_PedidoJaCobrado_NaoCobraDeNovoERepublicaOResultado()
        {
            var existing = OrderPayment.Process(Order, Customer, 100m, "BRL", "card", SimulatedGateway.DeclinedToken, Now);
            _payments.FindByOrderAsync(Order, Arg.Any<CancellationToken>()).Returns(existing);

            await Handler().Handle(Command(token: "tok_ok"), TestContext.Current.CancellationToken);

            _payments.DidNotReceiveWithAnyArgs().Add(default!);
            _publisher.Received(1).Publish(Arg.Is<PaymentFailed>(e => e.PaymentId == existing.Id.Value));
        }

        [Fact]
        public async Task ProcessPayment_ColisaoNoBanco_DeixaAExcecaoSubirParaReentregar()
        {
            _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
                .ThrowsAsync(new DuplicateKeyException("x", new InvalidOperationException()));

            await Assert.ThrowsAsync<DuplicateKeyException>(() => Handler().Handle(Command(), TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task ProcessPayment_ReentregaDepoisDaColisao_RepublicaSemCobrar()
        {
            var command = Command();
            var winner = OrderPayment.Process(Order, Customer, 100m, "BRL", "card", "tok_ok", Now);
            _payments.FindByOrderAsync(Order, Arg.Any<CancellationToken>()).Returns(winner);

            var result = await Handler().Handle(command, TestContext.Current.CancellationToken);

            Assert.True(result.IsSuccess);
            _payments.DidNotReceiveWithAnyArgs().Add(default!);
            _publisher.Received(1).Publish(Arg.Is<PaymentApproved>(e => e.PaymentId == winner.Id.Value));
            _inbox.Received(1).MarkProcessed(command.MessageId, ProcessPaymentHandler.Consumer);
        }

        [Fact]
        public async Task GetPaymentByOrder_PedidoSemPagamento_NaoEncontrado()
        {
            var result = await new GetPaymentByOrderHandler(_payments)
                .Handle(new GetPaymentByOrderQuery(Order, new Actor(Customer, false)), TestContext.Current.CancellationToken);

            Assert.Equal(PaymentErrors.NotFound, result.Error);
        }

        [Fact]
        public async Task ProcessPayment_SemPedido_Falha()
        {
            var result = await Handler().Handle(Command() with { OrderId = Guid.Empty }, TestContext.Current.CancellationToken);

            Assert.True(result.IsFailure);
        }

        [Fact]
        public async Task GetPaymentByOrder_SoODonoOuAdminVe()
        {
            var payment = OrderPayment.Process(Order, Customer, 100m, "BRL", "pix", null, Now);
            _payments.FindByOrderAsync(Order, Arg.Any<CancellationToken>()).Returns(payment);
            var handler = new GetPaymentByOrderHandler(_payments);

            var own = await handler.Handle(new GetPaymentByOrderQuery(Order, new Actor(Customer, false)), TestContext.Current.CancellationToken);
            var other = await handler.Handle(new GetPaymentByOrderQuery(Order, new Actor(Guid.CreateVersion7(), false)), TestContext.Current.CancellationToken);
            var admin = await handler.Handle(new GetPaymentByOrderQuery(Order, new Actor(Guid.CreateVersion7(), true)), TestContext.Current.CancellationToken);

            Assert.Equal(("approved", "pix"), (own.Value.Status, own.Value.Method));
            Assert.Equal(PaymentErrors.NotFound, other.Error);
            Assert.True(admin.IsSuccess);
        }

        private RefundPaymentHandler Refund() => new(_payments, _inbox, _publisher, _unitOfWork, _clock);

        [Fact]
        public async Task Refund_PedidoCanceladoDepoisDeCobrado_EstornaUmaVez()
        {
            var payment = OrderPayment.Process(Order, Customer, 100m, "BRL", "pix", null, Now);
            _payments.FindByOrderAsync(Order, Arg.Any<CancellationToken>()).Returns(payment);

            await Refund().Handle(new RefundPaymentCommand(Guid.CreateVersion7(), Order, Customer), TestContext.Current.CancellationToken);
            await Refund().Handle(new RefundPaymentCommand(Guid.CreateVersion7(), Order, Customer), TestContext.Current.CancellationToken);

            Assert.Equal((PaymentStatus.Refunded, Now), (payment.Status, payment.RefundedAt));
            _publisher.Received(1).Publish(Arg.Is<PaymentRefunded>(e => e.OrderId == Order && e.Amount == 100m && e.CustomerId == Customer));
        }

        [Fact]
        public async Task Refund_PagamentoRecusado_NaoEstorna()
        {
            _payments.FindByOrderAsync(Order, Arg.Any<CancellationToken>())
                .Returns(OrderPayment.Process(Order, Customer, 100m, "BRL", "card", SimulatedGateway.DeclinedToken, Now));

            await Refund().Handle(new RefundPaymentCommand(Guid.CreateVersion7(), Order, Customer), TestContext.Current.CancellationToken);

            _publisher.DidNotReceiveWithAnyArgs().Publish(default!);
        }

        [Fact]
        public async Task Refund_CanceladoAntesDaCobranca_BarraACobrancaAtrasada()
        {
            await Refund().Handle(new RefundPaymentCommand(Guid.CreateVersion7(), Order, Customer), TestContext.Current.CancellationToken);

            var voided = (OrderPayment)_payments.ReceivedCalls().Single(call => call.GetMethodInfo().Name == nameof(IPaymentRepository.Add)).GetArguments()[0]!;
            Assert.Equal((PaymentStatus.Declined, "Payment.OrderCancelled"), (voided.Status, voided.DeclineReason));

            _payments.FindByOrderAsync(Order, Arg.Any<CancellationToken>()).Returns(voided);
            await Handler().Handle(Command(), TestContext.Current.CancellationToken);
            _publisher.Received(1).Publish(Arg.Is<PaymentFailed>(e => e.Reason == "Payment.OrderCancelled"));
        }

        [Fact]
        public void Outcome_Estornado_RespondeFalha()
        {
            var payment = OrderPayment.Process(Order, Customer, 100m, "BRL", "pix", null, Now);
            payment.Refund(Now);

            Assert.Equal("Payment.Refunded", Assert.IsType<PaymentFailed>(PaymentIntegrationEvents.Outcome(payment, Now)).Reason);
        }
    }
}
