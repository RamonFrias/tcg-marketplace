using BuildingBlocks.Application;
using BuildingBlocks.Contracts.Ordering;
using BuildingBlocks.Contracts.Payment;
using BuildingBlocks.SharedKernel;
using Ordering.Domain.Orders;

namespace Ordering.Application.UseCases.Orders;

public interface IOrderRepository
{
    Task<Order?> FindAsync(Guid orderId, CancellationToken cancellationToken);

    /// <summary>Os pedidos mais recentes do cliente.</summary>
    Task<IReadOnlyList<Order>> ListByCustomerAsync(Guid customerId, int take, CancellationToken cancellationToken);

    void Add(Order order);
}

/// <summary>Efeito do CheckoutRequested do Cart: o checkout vira pedido pendente (a saga começa em seguida).</summary>
public sealed record PlaceOrderCommand(Guid MessageId, PlaceOrderData Data) : ICommand;

/// <summary>Passo 1 da saga: pedir ao Inventory a reserva do estoque.</summary>
public sealed record RequestStockReservationCommand(Guid OrderId) : ICommand;

/// <summary>O Inventory reservou: registra o prazo da reserva.</summary>
public sealed record RecordStockReservedCommand(Guid OrderId, DateTimeOffset ExpiresAt) : ICommand;

/// <summary>
/// Passo 2 da saga: pedir a cobrança. O token do cartão não fica na tabela do pedido, mas vai no PaymentRequested e, por
/// isso, no Outbox (ADR 0016).
/// </summary>
public sealed record RequestPaymentCommand(Guid OrderId, string? CardToken) : ICommand;

/// <summary>Pagamento aprovado: confirma o pedido e publica OrderConfirmed.</summary>
public sealed record ConfirmOrderCommand(Guid OrderId, Guid PaymentId, string AuthorizationCode) : ICommand;

/// <summary>Recusa ou timeout: cancela o pedido e publica OrderCancelled (o Inventory devolve a reserva).</summary>
public sealed record CancelOrderCommand(Guid OrderId, string Reason, string Message) : ICommand;

/// <summary>
/// Consumidor idempotente do CheckoutRequested: mensagem repetida é ignorada pelo Inbox e checkout repetido (mesmo id)
/// não abre outro pedido. Checkout inválido vai para a dead-letter; o carrinho destrava sozinho depois de 30 min.
/// </summary>
public sealed class PlaceOrderHandler(
    IOrderRepository orders,
    IInbox inbox,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<PlaceOrderCommand>
{
    public const string Consumer = "ordering.checkout-requested";

    public async Task<Result> Handle(PlaceOrderCommand command, CancellationToken cancellationToken)
    {
        if (await inbox.HasProcessedAsync(command.MessageId, Consumer, cancellationToken))
        {
            return Result.Success();
        }

        if (await orders.FindAsync(command.Data.OrderId, cancellationToken) is null)
        {
            var order = Order.Place(command.Data, clock.GetUtcNow());
            if (order.IsFailure)
            {
                return Result.Failure(order.Error);
            }

            orders.Add(order.Value);
        }

        inbox.MarkProcessed(command.MessageId, Consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>
/// Handlers dos passos da saga. São chamados pelas activities, que podem rodar mais de uma vez: cada um olha o estado do
/// pedido e não faz nada se o passo já aconteceu. Publicar o pedido de reserva ou de cobrança de novo é seguro, porque
/// Inventory e Payment respondem pelo pedido (ADR 0016).
/// </summary>
public sealed class RequestStockReservationHandler(
    IOrderRepository orders,
    IIntegrationEventPublisher publisher,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<RequestStockReservationCommand>
{
    public async Task<Result> Handle(RequestStockReservationCommand command, CancellationToken cancellationToken)
    {
        var order = await orders.FindAsync(command.OrderId, cancellationToken);
        if (order is null)
        {
            return Result.Failure(OrderErrors.NotFound);
        }

        if (order.Status == OrderStatus.Pending && !order.IsStockReserved)
        {
            publisher.Publish(OrderingIntegrationEvents.StockReservationRequested(order, clock.GetUtcNow()));
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return Result.Success();
    }
}

public sealed class RecordStockReservedHandler(
    IOrderRepository orders,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<RecordStockReservedCommand>
{
    public async Task<Result> Handle(RecordStockReservedCommand command, CancellationToken cancellationToken)
    {
        var order = await orders.FindAsync(command.OrderId, cancellationToken);
        if (order is null)
        {
            return Result.Failure(OrderErrors.NotFound);
        }

        if (order.MarkStockReserved(command.ExpiresAt, clock.GetUtcNow()))
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return Result.Success();
    }
}

public sealed class RequestPaymentHandler(
    IOrderRepository orders,
    IIntegrationEventPublisher publisher,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<RequestPaymentCommand>
{
    public async Task<Result> Handle(RequestPaymentCommand command, CancellationToken cancellationToken)
    {
        var order = await orders.FindAsync(command.OrderId, cancellationToken);
        if (order is null)
        {
            return Result.Failure(OrderErrors.NotFound);
        }

        if (order.Status == OrderStatus.Pending && order.IsStockReserved)
        {
            publisher.Publish(OrderingIntegrationEvents.PaymentRequested(order, command.CardToken, clock.GetUtcNow()));
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return Result.Success();
    }
}

public sealed class ConfirmOrderHandler(
    IOrderRepository orders,
    IIntegrationEventPublisher publisher,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<ConfirmOrderCommand>
{
    public async Task<Result> Handle(ConfirmOrderCommand command, CancellationToken cancellationToken)
    {
        var order = await orders.FindAsync(command.OrderId, cancellationToken);
        if (order is null)
        {
            return Result.Failure(OrderErrors.NotFound);
        }

        var now = clock.GetUtcNow();
        if (order.Confirm(command.PaymentId, command.AuthorizationCode, now))
        {
            publisher.Publish(OrderingIntegrationEvents.Confirmed(order, now));
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return Result.Success();
    }
}

public sealed class CancelOrderHandler(
    IOrderRepository orders,
    IIntegrationEventPublisher publisher,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<CancelOrderCommand>
{
    public async Task<Result> Handle(CancelOrderCommand command, CancellationToken cancellationToken)
    {
        var order = await orders.FindAsync(command.OrderId, cancellationToken);
        if (order is null)
        {
            return Result.Failure(OrderErrors.NotFound);
        }

        var now = clock.GetUtcNow();
        if (order.Cancel(command.Reason, command.Message, now))
        {
            publisher.Publish(OrderingIntegrationEvents.Cancelled(order, now));
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return Result.Success();
    }
}

/// <summary>Traduz o pedido para os contratos públicos.</summary>
public static class OrderingIntegrationEvents
{
    public static StockReservationRequested StockReservationRequested(Order order, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(order);
        return new StockReservationRequested(
            Guid.CreateVersion7(now),
            now,
            order.Id.Value,
            [.. order.Lines.Select(line => new StockReservationItem(line.ListingId, line.Quantity, line.UnitPrice.Amount))]);
    }

    public static PaymentRequested PaymentRequested(Order order, string? cardToken, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(order);
        return new PaymentRequested(
            Guid.CreateVersion7(now),
            now,
            order.Id.Value,
            order.CustomerId,
            order.Total.Amount,
            order.Total.Currency,
            order.PaymentMethod,
            cardToken);
    }

    public static OrderConfirmed Confirmed(Order order, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(order);
        return new OrderConfirmed(
            Guid.CreateVersion7(now),
            now,
            order.Id.Value,
            order.CustomerId,
            order.CustomerEmail,
            [.. order.SubOrders.Select(sub => new ConfirmedSubOrder(
                sub.ShopId,
                [.. sub.Lines.Select(line => new ConfirmedItem(line.ListingId, line.CardId, line.Quantity, line.UnitPrice.Amount))],
                sub.ShippingFee.Amount,
                sub.Total.Amount))],
            order.Total.Amount,
            order.Total.Currency);
    }

    public static OrderCancelled Cancelled(Order order, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(order);
        return new OrderCancelled(
            Guid.CreateVersion7(now),
            now,
            order.Id.Value,
            order.CustomerId,
            order.CustomerEmail,
            order.CancelReason ?? string.Empty,
            order.CancelMessage ?? string.Empty);
    }
}

/// <summary>Consulta de um pedido: só o cliente dele ou um admin (para os outros, 404).</summary>
public sealed record GetOrderQuery(Guid OrderId, Actor Actor) : IQuery<OrderResponse>;

/// <summary>Os últimos pedidos do cliente logado.</summary>
public sealed record ListMyOrdersQuery(Actor Actor) : IQuery<IReadOnlyList<OrderResponse>>;

public sealed record OrderResponse(
    Guid Id,
    string Status,
    string PaymentMethod,
    decimal Total,
    string Currency,
    IReadOnlyList<SubOrderResponse> SubOrders,
    DateTimeOffset PlacedAt,
    DateTimeOffset UpdatedAt,
    string? CancelReason,
    string? CancelMessage)
{
    public static OrderResponse From(Order order)
    {
        ArgumentNullException.ThrowIfNull(order);
        return new OrderResponse(
            order.Id.Value,
            order.Status.ToString().ToLowerInvariant(),
            order.PaymentMethod,
            order.Total.Amount,
            order.Total.Currency,
            [.. order.SubOrders.Select(sub => new SubOrderResponse(
                sub.ShopId,
                [.. sub.Lines.Select(line => new OrderLineResponse(line.ListingId, line.CardId, line.Quantity, line.UnitPrice.Amount))],
                sub.ShippingFee.Amount,
                sub.Total.Amount))],
            order.PlacedAt,
            order.UpdatedAt,
            order.CancelReason,
            order.CancelMessage);
    }
}

public sealed record SubOrderResponse(Guid ShopId, IReadOnlyList<OrderLineResponse> Items, decimal ShippingFee, decimal Total);

public sealed record OrderLineResponse(Guid ListingId, Guid CardId, int Quantity, decimal UnitPrice);

public sealed class GetOrderHandler(IOrderRepository orders) : IQueryHandler<GetOrderQuery, OrderResponse>
{
    public async Task<Result<OrderResponse>> Handle(GetOrderQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var order = await orders.FindAsync(query.OrderId, cancellationToken);
        return order is not null && query.Actor.CanManage(order.CustomerId)
            ? OrderResponse.From(order)
            : OrderErrors.NotFound;
    }
}

public sealed class ListMyOrdersHandler(IOrderRepository orders) : IQueryHandler<ListMyOrdersQuery, IReadOnlyList<OrderResponse>>
{
    public const int Take = 50;

    public async Task<Result<IReadOnlyList<OrderResponse>>> Handle(ListMyOrdersQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var mine = await orders.ListByCustomerAsync(query.Actor.UserId, Take, cancellationToken);
        return Result.Success<IReadOnlyList<OrderResponse>>([.. mine.Select(OrderResponse.From)]);
    }
}
