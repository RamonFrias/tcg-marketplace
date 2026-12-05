using System.Collections.Concurrent;
using Azure.Messaging.ServiceBus;

namespace BuildingBlocks.Messaging.Outbox;

/// <summary>Envia ao tópico do evento com MessageId = EventId, que o consumidor usa para descartar repetidas.</summary>
internal sealed class ServiceBusOutboxTransport(ServiceBusClient client) : IOutboxTransport, IAsyncDisposable
{
    // O sender é thread-safe e caro de criar: um por tópico, reaproveitado durante a vida do processo.
    private readonly ConcurrentDictionary<string, ServiceBusSender> _senders = new(StringComparer.Ordinal);

    public Task SendAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        var sender = _senders.GetOrAdd(message.Topic, client.CreateSender);
        var serviceBusMessage = new ServiceBusMessage(message.Payload)
        {
            MessageId = message.Id.ToString(),
            Subject = message.Type,
            ContentType = "application/json",
        };

        return sender.SendMessageAsync(serviceBusMessage, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var sender in _senders.Values)
        {
            await sender.DisposeAsync();
        }
    }
}
