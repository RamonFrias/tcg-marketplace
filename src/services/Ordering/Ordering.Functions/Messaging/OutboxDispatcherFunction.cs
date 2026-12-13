using BuildingBlocks.Messaging.Outbox;
using Microsoft.Azure.Functions.Worker;

namespace Ordering.Functions.Messaging;

/// <summary>A cada 5 segundos publica no Service Bus os eventos pendentes do Outbox do Ordering.</summary>
public sealed class OutboxDispatcherFunction(IOutboxDispatcher dispatcher)
{
    [Function("OrderingOutboxDispatcher")]
    public Task Run([TimerTrigger("*/5 * * * * *")] TimerInfo timer, CancellationToken cancellationToken) =>
        dispatcher.DispatchAsync(cancellationToken);
}
