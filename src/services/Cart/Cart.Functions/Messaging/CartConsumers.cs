using Azure.Messaging.ServiceBus;
using BuildingBlocks.Application;
using BuildingBlocks.Contracts.Inventory;
using BuildingBlocks.Contracts.Ordering;
using BuildingBlocks.Contracts.Shipping;
using BuildingBlocks.Functions;
using Cart.Application.UseCases.Carts;
using Cart.Application.UseCases.Listings;
using Cart.Application.UseCases.Shipping;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace Cart.Functions.Messaging;

/// <summary>Consumidores dos eventos de outros serviços, na subscription "cart" de cada tópico.</summary>
public sealed class CartConsumers(
    ICommandHandler<ApplyListingUpdateCommand> applyListing,
    ICommandHandler<CompleteCheckoutCommand> completeCheckout,
    ICommandHandler<ReleaseCheckoutCommand> releaseCheckout,
    ICommandHandler<ApplyShippingRateCommand> applyShippingRate,
    ILogger<CartConsumers> logger)
{
    private const string Subscription = "cart";

    [Function("CartShippingRateChangedConsumer")]
    public Task OnShippingRateChanged(
        [ServiceBusTrigger("shipping-rate-changed", Subscription, Connection = "messaging", AutoCompleteMessages = false)]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        CancellationToken cancellationToken) =>
        IntegrationEventConsumer.HandleAsync<ShippingRateChanged>(
            message,
            actions,
            logger,
            (rate, ct) => applyShippingRate.Handle(new ApplyShippingRateCommand(rate.ShopId, rate.Fee, rate.Currency, rate.Revision), ct),
            cancellationToken);

    [Function("CartOrderConfirmedConsumer")]
    public Task OnOrderConfirmed(
        [ServiceBusTrigger("order-confirmed", Subscription, Connection = "messaging", AutoCompleteMessages = false)]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        CancellationToken cancellationToken) =>
        IntegrationEventConsumer.HandleAsync<OrderConfirmed>(
            message,
            actions,
            logger,
            (order, ct) => completeCheckout.Handle(
                new CompleteCheckoutCommand(
                    order.EventId,
                    order.CustomerId,
                    order.OrderId,
                    [.. (order.SubOrders ?? []).SelectMany(sub => sub.Items ?? []).Select(item => item.ListingId)]),
                ct),
            cancellationToken);

    [Function("CartOrderCancelledConsumer")]
    public Task OnOrderCancelled(
        [ServiceBusTrigger("order-cancelled", Subscription, Connection = "messaging", AutoCompleteMessages = false)]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        CancellationToken cancellationToken) =>
        IntegrationEventConsumer.HandleAsync<OrderCancelled>(
            message,
            actions,
            logger,
            (order, ct) => releaseCheckout.Handle(new ReleaseCheckoutCommand(order.EventId, order.CustomerId, order.OrderId), ct),
            cancellationToken);

    [Function("CartListingUpdatedConsumer")]
    public Task OnListingUpdated(
        [ServiceBusTrigger("listing-updated", Subscription, Connection = "messaging", AutoCompleteMessages = false)]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        CancellationToken cancellationToken) =>
        IntegrationEventConsumer.HandleAsync<ListingUpdated>(
            message,
            actions,
            logger,
            (listing, ct) => applyListing.Handle(
                new ApplyListingUpdateCommand(
                    listing.ListingId,
                    listing.ShopId,
                    listing.CardId,
                    listing.Condition,
                    listing.Language,
                    listing.IsFoil,
                    listing.Edition,
                    listing.Price,
                    listing.Currency,
                    listing.Quantity,
                    listing.Revision),
                ct),
            cancellationToken);
}
