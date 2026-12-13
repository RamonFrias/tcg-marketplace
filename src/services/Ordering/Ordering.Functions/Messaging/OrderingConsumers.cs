using Azure.Messaging.ServiceBus;
using BuildingBlocks.Application;
using BuildingBlocks.Contracts.Cart;
using BuildingBlocks.Contracts.Inventory;
using BuildingBlocks.Contracts.Payment;
using BuildingBlocks.Functions;
using BuildingBlocks.SharedKernel;
using Microsoft.Azure.Functions.Worker;
using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;
using Microsoft.Extensions.Logging;
using Ordering.Application.UseCases.Orders;
using Ordering.Domain.Orders;
using Ordering.Functions.Sagas.Checkout;

namespace Ordering.Functions.Messaging;

/// <summary>
/// Entrada da saga e respostas dos outros serviços, na subscription "ordering" de cada tópico. As respostas viram
/// eventos externos da orquestração do pedido.
/// </summary>
public sealed class OrderingConsumers(
    ICommandHandler<PlaceOrderCommand> placeOrder,
    ILogger<OrderingConsumers> logger)
{
    private const string Subscription = "ordering";

    [Function("CheckoutRequestedConsumer")]
    public Task OnCheckoutRequested(
        [ServiceBusTrigger("checkout-requested", Subscription, Connection = "messaging", AutoCompleteMessages = false)]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        [DurableClient] DurableTaskClient client,
        CancellationToken cancellationToken) =>
        IntegrationEventConsumer.HandleAsync<CheckoutRequested>(
            message,
            actions,
            logger,
            async (checkout, ct) =>
            {
                var placed = await placeOrder.Handle(new PlaceOrderCommand(checkout.EventId, ToData(checkout)), ct);
                if (placed.IsFailure)
                {
                    return placed;
                }

                // Fora do Inbox de propósito: se a orquestração não subiu na primeira entrega (o pedido já foi gravado),
                // a reentrega encontra o Inbox marcado e mesmo assim inicia a saga que faltou.
                await SagaStarter.StartAsync(client, new CheckoutSagaInput(checkout.CheckoutId, checkout.CardToken), ct);
                return Result.Success();
            },
            cancellationToken);

    [Function("StockReservedConsumer")]
    public Task OnStockReserved(
        [ServiceBusTrigger("stock-reserved", Subscription, Connection = "messaging", AutoCompleteMessages = false)]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        [DurableClient] DurableTaskClient client,
        CancellationToken cancellationToken) =>
        IntegrationEventConsumer.HandleAsync<StockReserved>(
            message,
            actions,
            logger,
            (reply, ct) => SagaStarter.RaiseAsync(client, reply.OrderId, CheckoutSaga.StockEvent, new StockReply(true, reply.ExpiresAt, null, null), ct),
            cancellationToken);

    [Function("StockReservationRejectedConsumer")]
    public Task OnStockReservationRejected(
        [ServiceBusTrigger("stock-reservation-rejected", Subscription, Connection = "messaging", AutoCompleteMessages = false)]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        [DurableClient] DurableTaskClient client,
        CancellationToken cancellationToken) =>
        IntegrationEventConsumer.HandleAsync<StockReservationRejected>(
            message,
            actions,
            logger,
            (reply, ct) => SagaStarter.RaiseAsync(client, reply.OrderId, CheckoutSaga.StockEvent, new StockReply(false, null, reply.Reason, reply.Message), ct),
            cancellationToken);

    [Function("PaymentApprovedConsumer")]
    public Task OnPaymentApproved(
        [ServiceBusTrigger("payment-approved", Subscription, Connection = "messaging", AutoCompleteMessages = false)]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        [DurableClient] DurableTaskClient client,
        CancellationToken cancellationToken) =>
        IntegrationEventConsumer.HandleAsync<PaymentApproved>(
            message,
            actions,
            logger,
            (reply, ct) => SagaStarter.RaiseAsync(
                client, reply.OrderId, CheckoutSaga.PaymentEvent, new PaymentReply(true, reply.PaymentId, reply.AuthorizationCode, null, null), ct),
            cancellationToken);

    [Function("PaymentFailedConsumer")]
    public Task OnPaymentFailed(
        [ServiceBusTrigger("payment-failed", Subscription, Connection = "messaging", AutoCompleteMessages = false)]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        [DurableClient] DurableTaskClient client,
        CancellationToken cancellationToken) =>
        IntegrationEventConsumer.HandleAsync<PaymentFailed>(
            message,
            actions,
            logger,
            (reply, ct) => SagaStarter.RaiseAsync(
                client, reply.OrderId, CheckoutSaga.PaymentEvent, new PaymentReply(false, reply.PaymentId, null, reply.Reason, reply.Message), ct),
            cancellationToken);

    internal static PlaceOrderData ToData(CheckoutRequested checkout) => new(
        checkout.CheckoutId,
        checkout.CustomerId,
        checkout.CustomerEmail,
        checkout.PaymentMethod,
        [.. (checkout.Items ?? []).Select(item => (item.ListingId, item.ShopId, item.CardId, item.Quantity, item.UnitPrice))],
        [.. (checkout.Shipping ?? []).Select(shipping => (shipping.ShopId, shipping.Fee))],
        checkout.Total,
        checkout.Currency);
}

/// <summary>Inicia a saga e repassa respostas, sem duplicar nada.</summary>
public static class SagaStarter
{
    public static async Task StartAsync(DurableTaskClient client, CheckoutSagaInput input, CancellationToken cancellationToken)
    {
        var instanceId = CheckoutSaga.InstanceId(input.OrderId);
        if (await client.GetInstanceAsync(instanceId, cancellationToken) is not null)
        {
            return;
        }

        // Duas entregas ao mesmo tempo podem passar pela checagem. Com a deduplicação em todos os estados, a segunda
        // não substitui a instância (nem uma já terminada): falha, a mensagem volta para a fila e, na reentrega, a
        // checagem acima encontra a instância.
        var options = new StartOrchestrationOptions(instanceId).WithDedupeStatuses(Enum.GetValues<OrchestrationRuntimeStatus>());
        await client.ScheduleNewOrchestrationInstanceAsync(CheckoutSaga.Name, input, options, cancellationToken);
    }

    /// <summary>
    /// Repassa a resposta à saga. Se a saga já terminou (resposta atrasada ou repetida), não há a quem repassar e a
    /// mensagem é dada como tratada: o pedido já tem o seu final. Uma aprovação atrasada de pedido cancelado é
    /// estornada pelo Payment, que também recebe o OrderCancelled.
    /// </summary>
    public static async Task<Result> RaiseAsync(DurableTaskClient client, Guid orderId, string eventName, object reply, CancellationToken cancellationToken)
    {
        if (orderId == Guid.Empty)
        {
            return Result.Failure(OrderErrors.NotFound);
        }

        var instanceId = CheckoutSaga.InstanceId(orderId);
        var instance = await client.GetInstanceAsync(instanceId, cancellationToken);
        if (instance is null || instance.IsCompleted)
        {
            return Result.Success();
        }

        await client.RaiseEventAsync(instanceId, eventName, reply, cancellationToken);
        return Result.Success();
    }
}
