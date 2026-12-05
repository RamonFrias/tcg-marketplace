using BuildingBlocks.Messaging.Outbox;
using Microsoft.Azure.Functions.Worker;

namespace Store.Functions.Messaging;

/// <summary>A cada 5 segundos publica no Service Bus os eventos pendentes do Outbox do Store.</summary>
public sealed class OutboxDispatcherFunction(IOutboxDispatcher dispatcher)
{
    [Function("StoreOutboxDispatcher")]
    public Task Run([TimerTrigger("*/5 * * * * *")] TimerInfo timer, CancellationToken cancellationToken) =>
        dispatcher.DispatchAsync(cancellationToken);
}
