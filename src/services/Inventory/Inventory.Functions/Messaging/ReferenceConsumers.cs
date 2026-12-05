using Azure.Messaging.ServiceBus;
using BuildingBlocks.Application;
using BuildingBlocks.Contracts.Catalog;
using BuildingBlocks.Contracts.Store;
using BuildingBlocks.Functions;
using Inventory.Application.UseCases.References;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace Inventory.Functions.Messaging;

/// <summary>
/// Consumidores dos eventos de outros serviços, na subscription "inventory" de cada tópico (um tópico por evento).
/// A idempotência fica no handler (Inbox); aqui só lê, chama e liquida a mensagem.
/// </summary>
public sealed class ReferenceConsumers(
    ICommandHandler<RegisterKnownShopCommand> registerShop,
    ICommandHandler<RegisterKnownCardCommand> registerCard,
    ILogger<ReferenceConsumers> logger)
{
    private const string Subscription = "inventory";

    [Function("ShopRegisteredConsumer")]
    public Task OnShopRegistered(
        [ServiceBusTrigger("shop-registered", Subscription, Connection = "messaging", AutoCompleteMessages = false)]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        CancellationToken cancellationToken) =>
        IntegrationEventConsumer.HandleAsync<ShopRegistered>(
            message,
            actions,
            logger,
            (shop, ct) => registerShop.Handle(
                new RegisterKnownShopCommand(shop.EventId, shop.ShopId, shop.Slug, shop.Name, shop.City, shop.State, shop.OwnerId),
                ct),
            cancellationToken);

    [Function("CardRegisteredConsumer")]
    public Task OnCardRegistered(
        [ServiceBusTrigger("card-registered", Subscription, Connection = "messaging", AutoCompleteMessages = false)]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        CancellationToken cancellationToken) =>
        IntegrationEventConsumer.HandleAsync<CardRegistered>(
            message,
            actions,
            logger,
            (card, ct) => registerCard.Handle(
                new RegisterKnownCardCommand(
                    card.EventId,
                    card.CardId,
                    card.Game,
                    card.SetCode,
                    card.SetName,
                    card.CollectorNumber,
                    card.Name),
                ct),
            cancellationToken);
}
