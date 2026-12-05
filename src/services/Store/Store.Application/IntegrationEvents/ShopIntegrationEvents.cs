using Store.Domain.Shops;
using ShopRegistered = BuildingBlocks.Contracts.Store.ShopRegistered;

namespace Store.Application.IntegrationEvents;

/// <summary>Traduz a loja para o contrato público, só com o que os outros serviços usam.</summary>
public static class ShopIntegrationEvents
{
    public static ShopRegistered Registered(Shop shop, DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(shop);

        return new ShopRegistered(
            Guid.CreateVersion7(occurredAt),
            occurredAt,
            shop.Id.Value,
            shop.Slug.Value,
            shop.Name,
            shop.City,
            shop.State,
            shop.OwnerId);
    }
}
