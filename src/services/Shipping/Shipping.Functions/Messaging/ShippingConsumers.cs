using Azure.Messaging.ServiceBus;
using BuildingBlocks.Application;
using BuildingBlocks.Contracts.Ordering;
using BuildingBlocks.Contracts.Store;
using BuildingBlocks.Functions;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using Shipping.Application.UseCases;

namespace Shipping.Functions.Messaging;

/// <summary>Consumidores dos eventos de outros serviços, na subscription "shipping" de cada tópico.</summary>
public sealed class ShippingConsumers(
    ICommandHandler<RegisterShopCommand> registerShop,
    ICommandHandler<CreateShipmentsCommand> createShipments,
    ILogger<ShippingConsumers> logger)
{
    private const string Subscription = "shipping";

    [Function("ShippingShopRegisteredConsumer")]
    public Task OnShopRegistered(
        [ServiceBusTrigger("shop-registered", Subscription, Connection = "messaging", AutoCompleteMessages = false)]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        CancellationToken cancellationToken) =>
        IntegrationEventConsumer.HandleAsync<ShopRegistered>(
            message,
            actions,
            logger,
            (shop, ct) => registerShop.Handle(new RegisterShopCommand(shop.EventId, shop.ShopId, shop.OwnerId), ct),
            cancellationToken);

    [Function("ShippingOrderConfirmedConsumer")]
    public Task OnOrderConfirmed(
        [ServiceBusTrigger("order-confirmed", Subscription, Connection = "messaging", AutoCompleteMessages = false)]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        CancellationToken cancellationToken) =>
        IntegrationEventConsumer.HandleAsync<OrderConfirmed>(
            message,
            actions,
            logger,
            (order, ct) => createShipments.Handle(
                new CreateShipmentsCommand(
                    order.EventId,
                    order.OrderId,
                    order.CustomerId,
                    order.CustomerEmail,
                    [.. (order.SubOrders ?? []).Select(sub => new ConfirmedShop(sub.ShopId, (sub.Items ?? []).Sum(item => item.Quantity), sub.ShippingFee))]),
                ct),
            cancellationToken);
}
