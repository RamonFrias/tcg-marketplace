namespace BuildingBlocks.Messaging.Inbox;

/// <summary>Mensagem já tratada por um consumidor do serviço (tabela inbox_messages, chave MessageId + Consumer).</summary>
public sealed class InboxMessage(Guid messageId, string consumer, DateTimeOffset processedAt)
{
    public const int MaxConsumerLength = 100;

    public Guid MessageId { get; private set; } = messageId;

    public string Consumer { get; private set; } = consumer;

    public DateTimeOffset ProcessedAt { get; private set; } = processedAt;
}
