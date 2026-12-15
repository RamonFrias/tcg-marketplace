using Microsoft.Extensions.Logging;
using Notification.Application.UseCases;
using Notification.Domain.Notifications;

namespace Notification.Infrastructure.Channels;

/// <summary>
/// Canal simulado (ADR 0018): o aviso "sai" como uma linha de log, visível no dashboard do Aspire. Não registra o e-mail
/// do cliente no log, só se havia um, para não espalhar dado pessoal.
/// </summary>
internal sealed partial class LogNotificationChannel(ILogger<LogNotificationChannel> logger) : INotificationChannel
{
    public void Deliver(CustomerNotification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);
        LogDelivered(logger, notification.Kind, notification.CustomerId, notification.OrderId, notification.Email is not null, notification.Subject);
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Aviso {Kind} para o cliente {CustomerId} (pedido {OrderId}, com e-mail: {HasEmail}): {Subject}")]
    private static partial void LogDelivered(ILogger logger, NotificationKind kind, Guid customerId, Guid orderId, bool hasEmail, string subject);
}
