namespace BuildingBlocks.Messaging.Outbox;

/// <summary>Envia ao transporte as mensagens já travadas pelo dispatcher. Uma falha não impede as outras do lote.</summary>
public static class OutboxBatch
{
    public static async Task<int> PublishAsync(
        IReadOnlyList<OutboxMessage> messages,
        IOutboxTransport transport,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(transport);

        var published = 0;
        foreach (var message in messages)
        {
            try
            {
                await transport.SendAsync(message, cancellationToken);
                message.MarkPublished(now);
                published++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Fica pendente: tenta de novo depois da espera, até OutboxMessage.MaxAttempts.
                message.MarkFailed(ex.Message, now);
            }
        }

        return published;
    }
}

/// <summary>Quem entrega a mensagem do Outbox ao broker. Em produção e no ambiente local, o Service Bus.</summary>
public interface IOutboxTransport
{
    Task SendAsync(OutboxMessage message, CancellationToken cancellationToken);
}

/// <summary>Publica um lote de mensagens pendentes do Outbox do serviço. Chamado pela Function de timer.</summary>
public interface IOutboxDispatcher
{
    Task<int> DispatchAsync(CancellationToken cancellationToken);
}
