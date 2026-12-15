using Azure.Messaging.ServiceBus;
using BuildingBlocks.Application;
using BuildingBlocks.Contracts.Ordering;
using BuildingBlocks.Contracts.Payment;
using BuildingBlocks.Contracts.Shipping;
using BuildingBlocks.Functions;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using Notification.Application.UseCases;

namespace Notification.Functions.Messaging;

/// <summary>Consumidores dos eventos que viram aviso ao cliente, na subscription "notification" de cada tópico.</summary>
public sealed class NotificationConsumers(
    ICommandHandler<NotifyCustomerCommand> notify,
    ILogger<NotificationConsumers> logger)
{
    private const string Subscription = "notification";

    [Function("NotificationOrderConfirmedConsumer")]
    public Task OnOrderConfirmed(
        [ServiceBusTrigger("order-confirmed", Subscription, Connection = "messaging", AutoCompleteMessages = false)]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        CancellationToken cancellationToken) =>
        IntegrationEventConsumer.HandleAsync<OrderConfirmed>(
            message, actions, logger, (order, ct) => notify.Handle(NotificationTemplates.From(order), ct), cancellationToken);

    [Function("NotificationOrderCancelledConsumer")]
    public Task OnOrderCancelled(
        [ServiceBusTrigger("order-cancelled", Subscription, Connection = "messaging", AutoCompleteMessages = false)]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        CancellationToken cancellationToken) =>
        IntegrationEventConsumer.HandleAsync<OrderCancelled>(
            message, actions, logger, (order, ct) => notify.Handle(NotificationTemplates.From(order), ct), cancellationToken);

    [Function("NotificationPaymentRefundedConsumer")]
    public Task OnPaymentRefunded(
        [ServiceBusTrigger("payment-refunded", Subscription, Connection = "messaging", AutoCompleteMessages = false)]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        CancellationToken cancellationToken) =>
        IntegrationEventConsumer.HandleAsync<PaymentRefunded>(
            message, actions, logger, (refund, ct) => notify.Handle(NotificationTemplates.From(refund), ct), cancellationToken);

    [Function("NotificationShipmentShippedConsumer")]
    public Task OnShipmentShipped(
        [ServiceBusTrigger("shipment-shipped", Subscription, Connection = "messaging", AutoCompleteMessages = false)]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        CancellationToken cancellationToken) =>
        IntegrationEventConsumer.HandleAsync<ShipmentShipped>(
            message, actions, logger, (shipment, ct) => notify.Handle(NotificationTemplates.From(shipment), ct), cancellationToken);
}
