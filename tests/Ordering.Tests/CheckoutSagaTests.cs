using Microsoft.DurableTask;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Ordering.Functions.Sagas.Checkout;

namespace Ordering.Tests;

/// <summary>Orquestrador com o contexto do Durable mockado: cada resposta (ou o prazo) leva a um final.</summary>
public class CheckoutSagaTests
{
    private static readonly DateTime Now = new(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);

    private readonly TaskOrchestrationContext _context = Substitute.For<TaskOrchestrationContext>();
    private readonly Guid _order = Guid.CreateVersion7();

    public CheckoutSagaTests()
    {
        _context.GetInput<CheckoutSagaInput>().Returns(new CheckoutSagaInput(_order, "tok_ok"));
        _context.CurrentUtcDateTime.Returns(Now);
        _context.CallActivityAsync<bool>(Arg.Any<TaskName>(), Arg.Any<object?>(), Arg.Any<TaskOptions?>()).Returns(true);
        _context.CreateTimer(Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(new TaskCompletionSource().Task);
    }

    private void Stock(StockReply? reply) =>
        _context.WaitForExternalEvent<StockReply>(CheckoutSaga.StockEvent, Arg.Any<CancellationToken>())
            .Returns(reply is null ? new TaskCompletionSource<StockReply>().Task : Task.FromResult(reply));

    private void Payment(PaymentReply? reply) =>
        _context.WaitForExternalEvent<PaymentReply>(CheckoutSaga.PaymentEvent, Arg.Any<CancellationToken>())
            .Returns(reply is null ? new TaskCompletionSource<PaymentReply>().Task : Task.FromResult(reply));

    /// <summary>Faz vencer o prazo da espera que começa em seguida (o timer fica pronto na hora).</summary>
    private void TimerFires() => _context.CreateTimer(Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

    private static readonly StockReply Reserved = new(true, new DateTimeOffset(Now).AddMinutes(20), null, null);

    private void Called(string activity, Func<object?, bool>? input = null) =>
        _context.Received(1).CallActivityAsync<bool>(
            Arg.Is<TaskName>(name => name.Name == activity),
            Arg.Is<object?>(value => input == null || input(value)),
            Arg.Any<TaskOptions?>());

    private void NotCalled(string activity) =>
        _context.DidNotReceive().CallActivityAsync<bool>(Arg.Is<TaskName>(name => name.Name == activity), Arg.Any<object?>(), Arg.Any<TaskOptions?>());

    [Fact]
    public async Task Run_ReservadoEAprovado_Confirma()
    {
        var paymentId = Guid.CreateVersion7();
        Stock(Reserved);
        Payment(new PaymentReply(true, paymentId, "AUTH-1", null, null));

        var result = await CheckoutSaga.RunAsync(_context);

        Assert.Equal("confirmed", result);
        Called(CheckoutActivities.RequestStock);
        Called(CheckoutActivities.RecordStockReserved);
        Called(CheckoutActivities.RequestPayment, value => value is RequestPaymentInput { CardToken: "tok_ok" });
        Called(CheckoutActivities.Confirm, value => value is ConfirmInput c && c.PaymentId == paymentId && c.AuthorizationCode == "AUTH-1");
        NotCalled(CheckoutActivities.Cancel);
    }

    [Fact]
    public async Task Run_EstoqueRecusado_CancelaSemCobrar()
    {
        Stock(new StockReply(false, null, "Inventory.InsufficientStock", "faltou"));

        var result = await CheckoutSaga.RunAsync(_context);

        Assert.Equal("cancelled:Inventory.InsufficientStock", result);
        Called(CheckoutActivities.Cancel, value => value is CancelInput { Reason: "Inventory.InsufficientStock" });
        NotCalled(CheckoutActivities.RequestPayment);
    }

    [Fact]
    public async Task Run_EstoqueNaoResponde_CancelaPorTimeout()
    {
        Stock(null);
        TimerFires();

        var result = await CheckoutSaga.RunAsync(_context);

        Assert.Equal("cancelled:Ordering.ReservationTimeout", result);
        NotCalled(CheckoutActivities.RequestPayment);
        await _context.Received(1).CreateTimer(Now.Add(CheckoutSaga.ReservationTimeout), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Run_PagamentoRecusado_Cancela()
    {
        Stock(Reserved);
        Payment(new PaymentReply(false, Guid.CreateVersion7(), null, "Payment.CardDeclined", "recusado"));

        var result = await CheckoutSaga.RunAsync(_context);

        Assert.Equal("cancelled:Payment.CardDeclined", result);
        NotCalled(CheckoutActivities.Confirm);
    }

    [Fact]
    public async Task Run_PagamentoNaoResponde_CancelaPorTimeout()
    {
        Stock(Reserved);
        Payment(null);
        _context.CreateTimer(Now.Add(CheckoutSaga.PaymentTimeout), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        var result = await CheckoutSaga.RunAsync(_context);

        Assert.Equal("cancelled:Ordering.PaymentTimeout", result);
        NotCalled(CheckoutActivities.Confirm);
    }

    [Fact]
    public async Task Run_PassoEsgotaAsTentativas_CancelaComFalhaInterna()
    {
        _context.CallActivityAsync<bool>(Arg.Is<TaskName>(name => name.Name == CheckoutActivities.RequestStock), Arg.Any<object?>(), Arg.Any<TaskOptions?>())
            .ThrowsAsync(new TaskFailedException(CheckoutActivities.RequestStock, 1, new TaskFailureDetails("InvalidOperationException", "banco fora", null, null, null)));

        var result = await CheckoutSaga.RunAsync(_context);

        Assert.Equal("cancelled:Ordering.SagaFailed", result);
    }

    [Fact]
    public async Task Run_ConfirmacaoFalhaDepoisDeAprovado_CancelaParaOPaymentEstornar()
    {
        Stock(Reserved);
        Payment(new PaymentReply(true, Guid.CreateVersion7(), "AUTH-1", null, null));
        _context.CallActivityAsync<bool>(Arg.Is<TaskName>(name => name.Name == CheckoutActivities.Confirm), Arg.Any<object?>(), Arg.Any<TaskOptions?>())
            .ThrowsAsync(new TaskFailedException(CheckoutActivities.Confirm, 1, new TaskFailureDetails("InvalidOperationException", "banco fora", null, null, null)));

        var result = await CheckoutSaga.RunAsync(_context);

        Assert.Equal("cancelled:Ordering.SagaFailed", result);
        Called(CheckoutActivities.Cancel, value => value is CancelInput { Reason: "Ordering.SagaFailed" });
    }

    [Fact]
    public async Task Run_EsperaDoEstoque_UsaORelogioDoOrquestrador()
    {
        Stock(Reserved);
        Payment(new PaymentReply(true, Guid.CreateVersion7(), "AUTH-1", null, null));

        await CheckoutSaga.RunAsync(_context);

        await _context.Received(1).CreateTimer(Now.Add(CheckoutSaga.ReservationTimeout), Arg.Is<CancellationToken>(token => token.IsCancellationRequested));
        await _context.Received(1).CreateTimer(Now.Add(CheckoutSaga.PaymentTimeout), Arg.Is<CancellationToken>(token => token.IsCancellationRequested));
    }

    [Fact]
    public void InstanceId_DeterministicoPeloPedido() =>
        Assert.Equal($"checkout-{_order}", CheckoutSaga.InstanceId(_order));
}
