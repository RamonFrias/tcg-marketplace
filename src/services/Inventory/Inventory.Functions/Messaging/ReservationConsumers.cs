using Azure.Messaging.ServiceBus;
using BuildingBlocks.Application;
using BuildingBlocks.Contracts.Ordering;
using BuildingBlocks.Functions;
using Inventory.Application.UseCases.Reservations;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace Inventory.Functions.Messaging;

/// <summary>Passos da saga do checkout que tocam o estoque (ADR 0016), na subscription "inventory" de cada tópico.</summary>
public sealed class ReservationConsumers(
    ICommandHandler<ReserveStockCommand> reserve,
    ICommandHandler<CommitReservationCommand> commit,
    ICommandHandler<ReleaseReservationCommand> release,
    ILogger<ReservationConsumers> logger)
{
    private const string Subscription = "inventory";

    [Function("StockReservationRequestedConsumer")]
    public Task OnReservationRequested(
        [ServiceBusTrigger("stock-reservation-requested", Subscription, Connection = "messaging", AutoCompleteMessages = false)]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        CancellationToken cancellationToken) =>
        IntegrationEventConsumer.HandleAsync<StockReservationRequested>(
            message,
            actions,
            logger,
            (request, ct) => reserve.Handle(
                new ReserveStockCommand(
                    request.EventId,
                    request.OrderId,
                    [.. (request.Items ?? []).Select(item => new ReserveStockItem(item.ListingId, item.Quantity, item.UnitPrice))]),
                ct),
            cancellationToken);

    [Function("OrderConfirmedInventoryConsumer")]
    public Task OnOrderConfirmed(
        [ServiceBusTrigger("order-confirmed", Subscription, Connection = "messaging", AutoCompleteMessages = false)]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        CancellationToken cancellationToken) =>
        IntegrationEventConsumer.HandleAsync<OrderConfirmed>(
            message,
            actions,
            logger,
            (order, ct) => commit.Handle(new CommitReservationCommand(order.EventId, order.OrderId), ct),
            cancellationToken);

    [Function("OrderCancelledInventoryConsumer")]
    public Task OnOrderCancelled(
        [ServiceBusTrigger("order-cancelled", Subscription, Connection = "messaging", AutoCompleteMessages = false)]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        CancellationToken cancellationToken) =>
        IntegrationEventConsumer.HandleAsync<OrderCancelled>(
            message,
            actions,
            logger,
            (order, ct) => release.Handle(new ReleaseReservationCommand(order.EventId, order.OrderId), ct),
            cancellationToken);
}

/// <summary>A cada minuto devolve o estoque das reservas que venceram (20 min sem confirmação nem cancelamento).</summary>
public sealed partial class ReservationExpiryFunction(
    ICommandHandler<ExpireReservationsCommand> expire,
    ILogger<ReservationExpiryFunction> logger)
{
    [Function("ExpireStockReservations")]
    public async Task Run([TimerTrigger("0 */1 * * * *")] TimerInfo timer, CancellationToken cancellationToken)
    {
        var result = await expire.Handle(new ExpireReservationsCommand(), cancellationToken);
        if (result.IsFailure)
        {
            LogExpiryRetry(logger, result.Error.Code);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Vencimento de reservas fica para o próximo minuto: {Code}.")]
    private static partial void LogExpiryRetry(ILogger logger, string code);
}
