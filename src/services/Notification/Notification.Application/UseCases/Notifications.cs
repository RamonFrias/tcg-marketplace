using System.Globalization;
using BuildingBlocks.Application;
using BuildingBlocks.Contracts.Ordering;
using BuildingBlocks.Contracts.Payment;
using BuildingBlocks.Contracts.Shipping;
using BuildingBlocks.SharedKernel;
using Notification.Domain.Notifications;

namespace Notification.Application.UseCases;

public interface INotificationRepository
{
    /// <summary>Os avisos do cliente, do mais novo para o mais antigo.</summary>
    Task<PagedResult<CustomerNotification>> ListByCustomerAsync(Guid customerId, int page, int pageSize, CancellationToken cancellationToken);

    void Add(CustomerNotification notification);
}

/// <summary>Por onde o aviso "sai". Hoje é o log (ADR 0018); um provedor de e-mail entraria aqui.</summary>
public interface INotificationChannel
{
    void Deliver(CustomerNotification notification);
}

/// <summary>Registra o aviso gerado por um evento de integração.</summary>
public sealed record NotifyCustomerCommand(
    Guid MessageId,
    NotificationKind Kind,
    Guid CustomerId,
    string? Email,
    Guid OrderId,
    string Subject,
    string Body) : ICommand;

/// <summary>
/// Um aviso por evento: o Inbox descarta a mensagem repetida (cada tipo de evento tem o seu consumidor). O aviso sai no
/// canal depois de gravado; se o processo cair entre um e outro, o aviso fica na tabela e não sai no log (ADR 0018).
/// </summary>
public sealed class NotifyCustomerHandler(
    INotificationRepository notifications,
    INotificationChannel channel,
    IInbox inbox,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<NotifyCustomerCommand>
{
    public static string Consumer(NotificationKind kind) => kind switch
    {
        NotificationKind.OrderConfirmed => "notification.order-confirmed",
        NotificationKind.OrderCancelled => "notification.order-cancelled",
        NotificationKind.PaymentRefunded => "notification.payment-refunded",
        NotificationKind.ShipmentShipped => "notification.shipment-shipped",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Tipo de aviso desconhecido."),
    };

    public async Task<Result> Handle(NotifyCustomerCommand command, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(command.Kind))
        {
            return Result.Failure(NotificationErrors.InvalidNotification);
        }

        var consumer = Consumer(command.Kind);
        if (await inbox.HasProcessedAsync(command.MessageId, consumer, cancellationToken))
        {
            return Result.Success();
        }

        var created = CustomerNotification.Create(
            command.CustomerId,
            command.Email,
            command.Kind,
            command.OrderId,
            command.Subject,
            command.Body,
            command.MessageId,
            clock.GetUtcNow());
        if (created.IsFailure)
        {
            // Contrato quebrado: vai para a dead-letter.
            return Result.Failure(created.Error);
        }

        notifications.Add(created.Value);
        inbox.MarkProcessed(command.MessageId, consumer);

        // Duas entregas ao mesmo tempo: a segunda esbarra no Inbox, lança e é reentregue; aí cai no descarte acima.
        await unitOfWork.SaveChangesAsync(cancellationToken);
        channel.Deliver(created.Value);
        return Result.Success();
    }
}

/// <summary>O texto de cada aviso, a partir do evento.</summary>
public static class NotificationTemplates
{
    public static NotifyCustomerCommand From(OrderConfirmed order)
    {
        ArgumentNullException.ThrowIfNull(order);
        var shops = order.SubOrders?.Count ?? 0;
        return new NotifyCustomerCommand(
            order.EventId,
            NotificationKind.OrderConfirmed,
            order.CustomerId,
            order.CustomerEmail,
            order.OrderId,
            $"Pedido {Short(order.OrderId)} confirmado",
            $"Seu pedido {Short(order.OrderId)} foi confirmado: {shops} {(shops == 1 ? "loja" : "lojas")}, total de {Brl(order.Total)}. "
            + "Cada loja despacha a sua parte e você recebe o rastreio por aqui.");
    }

    public static NotifyCustomerCommand From(OrderCancelled order)
    {
        ArgumentNullException.ThrowIfNull(order);
        // A mensagem vem pronta do serviço que recusou; sem ela, um texto genérico (o código do motivo não é para o cliente).
        var reason = string.IsNullOrWhiteSpace(order.Message) ? "não foi possível concluir a compra" : order.Message.Trim();
        if (!reason.EndsWith('.') && !reason.EndsWith('!') && !reason.EndsWith('?'))
        {
            reason += ".";
        }

        return new NotifyCustomerCommand(
            order.EventId,
            NotificationKind.OrderCancelled,
            order.CustomerId,
            order.CustomerEmail,
            order.OrderId,
            $"Pedido {Short(order.OrderId)} cancelado",
            $"Seu pedido {Short(order.OrderId)} foi cancelado: {reason} Os itens voltaram para o carrinho.");
    }

    public static NotifyCustomerCommand From(PaymentRefunded refund)
    {
        ArgumentNullException.ThrowIfNull(refund);
        return new NotifyCustomerCommand(
            refund.EventId,
            NotificationKind.PaymentRefunded,
            refund.CustomerId,
            null,
            refund.OrderId,
            $"Estorno do pedido {Short(refund.OrderId)}",
            $"Estornamos {Brl(refund.Amount)} do pedido {Short(refund.OrderId)}, que foi cancelado depois da cobrança.");
    }

    public static NotifyCustomerCommand From(ShipmentShipped shipment)
    {
        ArgumentNullException.ThrowIfNull(shipment);
        return new NotifyCustomerCommand(
            shipment.EventId,
            NotificationKind.ShipmentShipped,
            shipment.CustomerId,
            shipment.CustomerEmail,
            shipment.OrderId,
            $"Parte do pedido {Short(shipment.OrderId)} enviada",
            $"Uma loja despachou a parte dela do pedido {Short(shipment.OrderId)}. Código de rastreio: {shipment.TrackingCode}.");
    }

    /// <summary>Os 8 últimos dígitos do id, só para leitura no assunto; o id completo vai no aviso (OrderId).</summary>
    private static string Short(Guid orderId) => $"#{orderId.ToString("N")[^8..].ToUpperInvariant()}";

    private static string Brl(decimal amount) => "R$ " + amount.ToString("#,##0.00", BrazilianNumbers);

    private static readonly NumberFormatInfo BrazilianNumbers = new() { NumberDecimalSeparator = ",", NumberGroupSeparator = "." };
}

public sealed record NotificationResponse(
    Guid Id,
    string Kind,
    Guid OrderId,
    string Subject,
    string Body,
    DateTimeOffset CreatedAt)
{
    public static NotificationResponse From(CustomerNotification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);
        var kind = notification.Kind switch
        {
            NotificationKind.OrderConfirmed => "order_confirmed",
            NotificationKind.OrderCancelled => "order_cancelled",
            NotificationKind.PaymentRefunded => "payment_refunded",
            _ => "shipment_shipped",
        };
        return new NotificationResponse(notification.Id.Value, kind, notification.OrderId, notification.Subject, notification.Body, notification.CreatedAt);
    }
}

/// <summary>Os avisos de quem está logado. O admin pode ver os de outro cliente com <see cref="CustomerId"/>.</summary>
public sealed record ListMyNotificationsQuery(Actor Actor, Guid? CustomerId = null, int Page = 1, int PageSize = 20)
    : IQuery<PagedResult<NotificationResponse>>;

public sealed class ListMyNotificationsHandler(INotificationRepository notifications)
    : IQueryHandler<ListMyNotificationsQuery, PagedResult<NotificationResponse>>
{
    public const int MaxPageSize = 50;

    public async Task<Result<PagedResult<NotificationResponse>>> Handle(ListMyNotificationsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Page is < 1 or > PagedResult<NotificationResponse>.MaxPage || query.PageSize is < 1 or > MaxPageSize)
        {
            return NotificationErrors.InvalidPage;
        }

        // Quem não é admin vê só os seus, mesmo pedindo os de outro: o id do outro é ignorado, sem revelar nada.
        var customer = query.Actor.IsAdmin && query.CustomerId is { } other ? other : query.Actor.UserId;
        var page = await notifications.ListByCustomerAsync(customer, query.Page, query.PageSize, cancellationToken);
        return new PagedResult<NotificationResponse>([.. page.Items.Select(NotificationResponse.From)], page.Page, page.PageSize, page.TotalCount);
    }
}
