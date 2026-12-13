using BuildingBlocks.SharedKernel;

namespace Notification.Domain.Notifications;

public readonly record struct NotificationId(Guid Value)
{
    public static NotificationId New() => new(Guid.CreateVersion7());

    public override string ToString() => Value.ToString();
}

/// <summary>O que aconteceu com o pedido do cliente.</summary>
public enum NotificationKind
{
    OrderConfirmed = 1,
    OrderCancelled = 2,
    PaymentRefunded = 3,
    ShipmentShipped = 4,
}

/// <summary>
/// Um aviso ao cliente sobre o pedido (ADR 0018). Não há envio de e-mail de verdade: o aviso fica nesta tabela, que o
/// cliente lê pela API, e sai no log. Nasce de um evento de integração, que fica guardado em <see cref="SourceEventId"/>.
/// </summary>
public sealed class CustomerNotification : AggregateRoot<NotificationId>
{
    public const int MaxEmailLength = 320;
    public const int MaxSubjectLength = 120;
    public const int MaxBodyLength = 1000;

    private CustomerNotification(
        NotificationId id,
        Guid customerId,
        string? email,
        NotificationKind kind,
        Guid orderId,
        string subject,
        string body,
        Guid sourceEventId,
        DateTimeOffset createdAt)
        : base(id)
    {
        CustomerId = customerId;
        Email = email;
        Kind = kind;
        OrderId = orderId;
        Subject = subject;
        Body = body;
        SourceEventId = sourceEventId;
        CreatedAt = createdAt;
    }

    public Guid CustomerId { get; private set; }

    /// <summary>E-mail do cliente, quando o evento traz (o PaymentRefunded não traz).</summary>
    public string? Email { get; private set; }

    public NotificationKind Kind { get; private set; }

    public Guid OrderId { get; private set; }

    public string Subject { get; private set; }

    public string Body { get; private set; }

    /// <summary>O evento de integração que gerou o aviso: um aviso por evento.</summary>
    public Guid SourceEventId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static Result<CustomerNotification> Create(
        Guid customerId,
        string? email,
        NotificationKind kind,
        Guid orderId,
        string subject,
        string body,
        Guid sourceEventId,
        DateTimeOffset now)
    {
        var address = string.IsNullOrWhiteSpace(email) ? null : email.Trim();
        var title = (subject ?? string.Empty).Trim();
        var text = (body ?? string.Empty).Trim();
        if (customerId == Guid.Empty || orderId == Guid.Empty || sourceEventId == Guid.Empty || !Enum.IsDefined(kind)
            || address?.Length > MaxEmailLength || title.Length is 0 or > MaxSubjectLength || text.Length is 0)
        {
            return NotificationErrors.InvalidNotification;
        }

        // Texto longo (motivo do cancelamento vindo de outro serviço) é cortado, não recusado: o aviso é o que importa.
        if (text.Length > MaxBodyLength)
        {
            text = string.Concat(text.AsSpan(0, MaxBodyLength - 1), "…");
        }

        return new CustomerNotification(NotificationId.New(), customerId, address, kind, orderId, title, text, sourceEventId, now);
    }
}

public static class NotificationErrors
{
    public static readonly Error InvalidNotification =
        Error.Validation("Notification.Invalid", "Evento sem os dados do aviso: cliente, pedido, assunto e texto.");

    public static readonly Error InvalidPage =
        Error.Validation("Notification.InvalidPage", "Página de 1 a 10.000 e tamanho de 1 a 50.");
}
