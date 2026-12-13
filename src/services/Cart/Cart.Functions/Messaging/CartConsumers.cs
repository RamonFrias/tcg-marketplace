using Azure.Messaging.ServiceBus;
using BuildingBlocks.Application;
using BuildingBlocks.Contracts.Inventory;
using BuildingBlocks.Functions;
using Cart.Application.UseCases.Listings;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace Cart.Functions.Messaging;

/// <summary>Consumidores dos eventos de outros serviços, na subscription "cart" de cada tópico.</summary>
public sealed class CartConsumers(
    ICommandHandler<ApplyListingUpdateCommand> applyListing,
    ILogger<CartConsumers> logger)
{
    private const string Subscription = "cart";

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
