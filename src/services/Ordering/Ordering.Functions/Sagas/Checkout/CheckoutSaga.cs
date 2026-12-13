using Microsoft.Azure.Functions.Worker;
using Microsoft.DurableTask;
using Ordering.Domain.Orders;

namespace Ordering.Functions.Sagas.Checkout;

/// <summary>
/// Entrada da orquestração. O token do cartão não fica na tabela do pedido; passa pelo histórico do Durable e pelo Outbox
/// do PaymentRequested (ADR 0016).
/// </summary>
public sealed record CheckoutSagaInput(Guid OrderId, string? CardToken);

/// <summary>Resposta do Inventory, repassada pelo consumidor do Ordering.</summary>
public sealed record StockReply(bool Reserved, DateTimeOffset? ExpiresAt, string? Reason, string? Message);

/// <summary>Resposta do Payment, repassada pelo consumidor do Ordering.</summary>
public sealed record PaymentReply(bool Approved, Guid PaymentId, string? AuthorizationCode, string? Reason, string? Message);

/// <summary>
/// Saga do checkout (ADR 0016): reserva o estoque, cobra e confirma; recusa ou timeout em qualquer passo cancela o
/// pedido, e o OrderCancelled faz o Inventory devolver a reserva. O orquestrador é reexecutado (replay): nada de relógio,
/// Guid, banco ou mensageria aqui dentro, só activities, timers e eventos externos.
/// </summary>
public static class CheckoutSaga
{
    public const string Name = "CheckoutSaga";
    public const string StockEvent = "StockReply";
    public const string PaymentEvent = "PaymentReply";

    /// <summary>Prazos de espera. Somam 7 min, abaixo dos 20 min da reserva: a confirmação chega antes do vencimento.</summary>
    public static readonly TimeSpan ReservationTimeout = TimeSpan.FromMinutes(2);

    public static readonly TimeSpan PaymentTimeout = TimeSpan.FromMinutes(5);

    /// <summary>Falha técnica (banco fora, por exemplo) tenta de novo; erro de negócio não chega aqui, vira cancelamento.</summary>
    private static readonly TaskOptions Retry = TaskOptions.FromRetryPolicy(new RetryPolicy(
        maxNumberOfAttempts: 4,
        firstRetryInterval: TimeSpan.FromSeconds(2),
        backoffCoefficient: 2));

    public static string InstanceId(Guid orderId) => $"checkout-{orderId}";

    [Function(Name)]
    public static Task<string> Run([OrchestrationTrigger] TaskOrchestrationContext context) => RunAsync(context);

    public static async Task<string> RunAsync(TaskOrchestrationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var input = context.GetInput<CheckoutSagaInput>()
            ?? throw new InvalidOperationException("A saga do checkout precisa do pedido.");

        try
        {
            return await ConductAsync(context, input);
        }
        catch (TaskFailedException)
        {
            // Uma activity esgotou as tentativas: cancela para o estoque voltar e o carrinho destravar; se já houve
            // cobrança, o Payment estorna ao receber o OrderCancelled. Se o cancelamento também falhar, a orquestração
            // termina com falha e o pedido fica pendente (aparece no dashboard).
            return await CancelAsync(context, input.OrderId, "Ordering.SagaFailed", "O checkout falhou por um erro interno.");
        }
    }

    private static async Task<string> ConductAsync(TaskOrchestrationContext context, CheckoutSagaInput input)
    {
        var orderId = input.OrderId;

        await context.CallActivityAsync<bool>(CheckoutActivities.RequestStock, orderId, Retry);
        var stock = await WaitAsync<StockReply>(context, StockEvent, ReservationTimeout);
        if (stock is null)
        {
            return await CancelAsync(context, orderId, OrderErrors.ReservationTimeout.Code, OrderErrors.ReservationTimeout.Message);
        }

        if (!stock.Reserved || stock.ExpiresAt is null)
        {
            return await CancelAsync(context, orderId, stock.Reason ?? "Inventory.Rejected", stock.Message ?? string.Empty);
        }

        await context.CallActivityAsync<bool>(CheckoutActivities.RecordStockReserved, new RecordStockInput(orderId, stock.ExpiresAt.Value), Retry);
        await context.CallActivityAsync<bool>(CheckoutActivities.RequestPayment, new RequestPaymentInput(orderId, input.CardToken), Retry);
        var payment = await WaitAsync<PaymentReply>(context, PaymentEvent, PaymentTimeout);
        if (payment is null)
        {
            return await CancelAsync(context, orderId, OrderErrors.PaymentTimeout.Code, OrderErrors.PaymentTimeout.Message);
        }

        if (!payment.Approved)
        {
            return await CancelAsync(context, orderId, payment.Reason ?? "Payment.Failed", payment.Message ?? string.Empty);
        }

        await context.CallActivityAsync<bool>(
            CheckoutActivities.Confirm,
            new ConfirmInput(orderId, payment.PaymentId, payment.AuthorizationCode ?? string.Empty),
            Retry);
        return "confirmed";
    }

    private static async Task<string> CancelAsync(TaskOrchestrationContext context, Guid orderId, string reason, string message)
    {
        await context.CallActivityAsync<bool>(CheckoutActivities.Cancel, new CancelInput(orderId, reason, message), Retry);
        return $"cancelled:{reason}";
    }

    /// <summary>Espera o evento ou o prazo, o que vier primeiro. Nulo = prazo vencido.</summary>
    private static async Task<T?> WaitAsync<T>(TaskOrchestrationContext context, string eventName, TimeSpan timeout)
        where T : class
    {
        using var cancel = new CancellationTokenSource();
        var reply = context.WaitForExternalEvent<T>(eventName, cancel.Token);
        var timer = context.CreateTimer(context.CurrentUtcDateTime.Add(timeout), cancel.Token);
        var winner = await Task.WhenAny(reply, timer);
        cancel.Cancel();
        return winner == reply ? await reply : null;
    }
}
