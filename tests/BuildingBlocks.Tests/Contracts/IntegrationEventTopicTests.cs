using BuildingBlocks.Contracts;
using BuildingBlocks.Contracts.Catalog;
using BuildingBlocks.Contracts.Store;

namespace BuildingBlocks.Tests.Contracts;

public class IntegrationEventTopicTests
{
    [Fact]
    public void For_EventosPublicados_UsaONomeEmKebabCase()
    {
        Assert.Equal("card-registered", IntegrationEventTopic.For<CardRegistered>());
        Assert.Equal("shop-registered", IntegrationEventTopic.For<ShopRegistered>());
    }

    [Fact]
    public void For_VersaoNova_SeparaONumeroDaVersao()
    {
        Assert.Equal("stock-reserved-v2", IntegrationEventTopic.For<StockReservedV2>());
        Assert.Equal("stock-reserved-v12", IntegrationEventTopic.For<StockReservedV12>());
    }

    [Fact]
    public void For_TipoQueNaoEEvento_LancaArgumentException()
    {
        Assert.Throws<ArgumentException>(() => IntegrationEventTopic.For(typeof(string)));
    }

    private sealed record StockReservedV2(Guid EventId, DateTimeOffset OccurredAt) : IIntegrationEvent;

    private sealed record StockReservedV12(Guid EventId, DateTimeOffset OccurredAt) : IIntegrationEvent;
}
