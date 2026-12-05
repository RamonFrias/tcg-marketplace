using BuildingBlocks.Contracts;

namespace BuildingBlocks.Messaging.Outbox;

/// <summary>
/// Evento de integração gravado na tabela outbox_messages, na mesma transação do agregado.
/// O dispatcher envia ao Service Bus e marca <see cref="ProcessedAt"/>; se falhar, conta a tentativa e agenda a próxima
/// com espera crescente (<see cref="Backoff"/>), para uma queda curta do broker não esgotar as tentativas.
/// </summary>
public sealed class OutboxMessage
{
    public const int MaxTypeLength = 200;
    public const int MaxErrorLength = 2000;

    /// <summary>
    /// Depois de tantas falhas a mensagem para de ser tentada e fica na tabela para análise e reenvio manual.
    /// Com a espera crescente limitada a <see cref="MaxBackoff"/>, isso cobre cerca de 4 horas de broker fora.
    /// </summary>
    public const int MaxAttempts = 50;

    public static readonly TimeSpan MaxBackoff = TimeSpan.FromMinutes(5);

    private OutboxMessage(Guid id, string type, string topic, string payload, DateTimeOffset occurredAt)
    {
        Id = id;
        Type = type;
        Topic = topic;
        Payload = payload;
        OccurredAt = occurredAt;
    }

    /// <summary>O EventId do evento. Vira o MessageId no Service Bus, a chave de idempotência do consumidor.</summary>
    public Guid Id { get; private set; }

    /// <summary>Nome do contrato (ex.: ShopRegistered). Vai no Subject da mensagem.</summary>
    public string Type { get; private set; }

    public string Topic { get; private set; }

    /// <summary>O evento em JSON (<see cref="IntegrationEventJson"/>).</summary>
    public string Payload { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public DateTimeOffset? ProcessedAt { get; private set; }

    public int Attempts { get; private set; }

    public string? LastError { get; private set; }

    /// <summary>Antes disso o dispatcher não tenta de novo. Nulo = pode tentar já.</summary>
    public DateTimeOffset? NextAttemptAt { get; private set; }

    /// <summary>Esgotou as tentativas sem publicar: precisa de análise.</summary>
    public bool HasGivenUp => ProcessedAt is null && Attempts >= MaxAttempts;

    public static OutboxMessage From(IIntegrationEvent integrationEvent)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);

        var type = integrationEvent.GetType();
        return new OutboxMessage(
            integrationEvent.EventId,
            type.Name,
            IntegrationEventTopic.For(type),
            IntegrationEventJson.Serialize(integrationEvent),
            integrationEvent.OccurredAt);
    }

    /// <summary>Espera antes da próxima tentativa: 2, 4, 8... segundos, até <see cref="MaxBackoff"/>.</summary>
    public static TimeSpan Backoff(int attempts)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attempts, 1);

        var seconds = Math.Pow(2, Math.Min(attempts, 20));
        return TimeSpan.FromSeconds(Math.Min(seconds, MaxBackoff.TotalSeconds));
    }

    public void MarkPublished(DateTimeOffset now)
    {
        ProcessedAt = now;
        LastError = null;
        NextAttemptAt = null;
    }

    public void MarkFailed(string error, DateTimeOffset now)
    {
        Attempts++;
        LastError = error.Length <= MaxErrorLength ? error : error[..MaxErrorLength];
        NextAttemptAt = now + Backoff(Attempts);
    }
}
