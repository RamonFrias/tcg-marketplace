using Azure.Messaging.ServiceBus;
using BuildingBlocks.Application;
using BuildingBlocks.Contracts.Catalog;
using BuildingBlocks.Contracts.Inventory;
using BuildingBlocks.Functions;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using Search.Application.UseCases.Cards;
using Search.Application.UseCases.Offers;

namespace Search.Functions.Messaging;

/// <summary>
/// Consumidores na subscription "search" dos tópicos card-registered (Catalog) e listing-updated (Inventory).
/// A idempotência está nos handlers (upsert do card e revisão da oferta), sem Inbox.
/// </summary>
public sealed class SearchConsumers(
    ICommandHandler<IndexCatalogCardCommand> indexCard,
    ICommandHandler<ApplyListingUpdateCommand> applyListing,
    ILogger<SearchConsumers> logger)
{
    private const string Subscription = "search";

    [Function("SearchCardRegisteredConsumer")]
    public Task OnCardRegistered(
        [ServiceBusTrigger("card-registered", Subscription, Connection = "messaging", AutoCompleteMessages = false)]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        CancellationToken cancellationToken) =>
        IntegrationEventConsumer.HandleAsync<CardRegistered>(
            message,
            actions,
            logger,
            (card, ct) => indexCard.Handle(
                new IndexCatalogCardCommand(
                    card.CardId,
                    card.Game,
                    card.SetCode,
                    card.SetName,
                    card.CollectorNumber,
                    card.Name,
                    card.Rarity,
                    card.ImageUrl),
                ct),
            cancellationToken);

    [Function("SearchListingUpdatedConsumer")]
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
                    listing.CardId,
                    listing.ShopId,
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
