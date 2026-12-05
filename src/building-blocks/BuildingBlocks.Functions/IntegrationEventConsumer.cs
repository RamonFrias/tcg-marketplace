using Azure.Messaging.ServiceBus;
using BuildingBlocks.Contracts;
using BuildingBlocks.SharedKernel;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace BuildingBlocks.Functions;

/// <summary>
/// Passos comuns de um consumidor de evento (Function com ServiceBusTrigger e AutoCompleteMessages = false):
/// lê o contrato, chama o handler do Application e liquida a mensagem.
/// - corpo inválido ou erro de regra (permanente): dead-letter com o motivo, sem novas tentativas;
/// - exceção (transitório, ex.: banco fora): sobe, o Service Bus entrega de novo e, no limite, manda para a dead-letter.
/// </summary>
public static partial class IntegrationEventConsumer
{
    public static async Task HandleAsync<TEvent>(
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        ILogger logger,
        Func<TEvent, CancellationToken, Task<Result>> handle,
        CancellationToken cancellationToken)
        where TEvent : class, IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(handle);

        var integrationEvent = IntegrationEventJson.Deserialize<TEvent>(message.Body.ToString());
        if (integrationEvent is null)
        {
            LogInvalidPayload(logger, message.MessageId, typeof(TEvent).Name);
            await actions.DeadLetterMessageAsync(
                message,
                deadLetterReason: "InvalidPayload",
                deadLetterErrorDescription: $"O corpo não é um {typeof(TEvent).Name} válido.",
                cancellationToken: cancellationToken);
            return;
        }

        var result = await handle(integrationEvent, cancellationToken);
        if (result.IsFailure)
        {
            LogRejected(logger, integrationEvent.EventId, typeof(TEvent).Name, result.Error.Code);
            await actions.DeadLetterMessageAsync(
                message,
                deadLetterReason: result.Error.Code,
                deadLetterErrorDescription: result.Error.Message,
                cancellationToken: cancellationToken);
            return;
        }

        await actions.CompleteMessageAsync(message, cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Mensagem {MessageId} não é um {EventType} válido; enviada para a dead-letter.")]
    private static partial void LogInvalidPayload(ILogger logger, string messageId, string eventType);

    [LoggerMessage(Level = LogLevel.Error, Message = "Evento {EventId} ({EventType}) recusado pela regra {ErrorCode}; enviado para a dead-letter.")]
    private static partial void LogRejected(ILogger logger, Guid eventId, string eventType, string errorCode);
}
