using BuildingBlocks.SharedKernel;
using Inventory.Application.IntegrationEvents;
using Inventory.Domain.Listings;
using Inventory.Tests.Domain;

namespace Inventory.Tests.Application;

public class ListingIntegrationEventsTests
{
    private static readonly DateTimeOffset Later = new(2026, 12, 5, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Updated_Oferta_LevaOEstadoInteiroEARevisao()
    {
        var listing = ListingTests.Create(condition: CardCondition.LightlyPlayed, price: Money.Brl(19.9m), quantity: 4).Value;
        listing.ChangeQuantity(2, Later);

        var integrationEvent = ListingIntegrationEvents.Updated(listing, Later);

        Assert.NotEqual(Guid.Empty, integrationEvent.EventId);
        Assert.Equal(Later, integrationEvent.OccurredAt);
        Assert.Equal(listing.Id.Value, integrationEvent.ListingId);
        Assert.Equal(listing.ShopId, integrationEvent.ShopId);
        Assert.Equal(listing.CardId, integrationEvent.CardId);
        Assert.Equal("LP", integrationEvent.Condition);
        Assert.Equal("PT", integrationEvent.Language);
        Assert.True(integrationEvent.IsFoil);
        Assert.Equal("1ª edição", integrationEvent.Edition);
        Assert.Equal(19.9m, integrationEvent.Price);
        Assert.Equal("BRL", integrationEvent.Currency);
        Assert.Equal(2, integrationEvent.Quantity);
        Assert.Equal(2, integrationEvent.Revision);
    }

    [Fact]
    public void Updated_DuasVezes_GeraEventIdsDiferentes()
    {
        var listing = ListingTests.Create().Value;

        Assert.NotEqual(
            ListingIntegrationEvents.Updated(listing, Later).EventId,
            ListingIntegrationEvents.Updated(listing, Later).EventId);
    }
}
