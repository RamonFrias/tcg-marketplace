using BuildingBlocks.Messaging.Outbox;
using Microsoft.Azure.Functions.Worker;

namespace Shipping.Functions.Messaging;

/// <summary>A cada 5 segundos publica no Service Bus os eventos pendentes do Outbox do Shipping.</summary>
public sealed class OutboxDispatcherFunction(IOutboxDispatcher dispatcher)
{
    [Function("ShippingOutboxDispatcher")]
    public Task Run([TimerTrigger("*/5 * * * * *")] TimerInfo timer, CancellationToken cancellationToken) =>
        dispatcher.DispatchAsync(cancellationToken);
}
