using BuildingBlocks.Application;
using BuildingBlocks.SharedKernel;
using Store.Application.Abstractions;
using Store.Application.IntegrationEvents;
using Store.Domain.Shops;

namespace Store.Application.UseCases.Shops.RegisterShop;

public sealed class RegisterShopHandler(
    IShopRepository shops,
    IIntegrationEventPublisher publisher,
    IUnitOfWork unitOfWork,
    TimeProvider clock)
    : ICommandHandler<RegisterShopCommand, Guid>
{
    public async Task<Result<Guid>> Handle(RegisterShopCommand command, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var created = Shop.Create(
            command.Name,
            command.Slug,
            command.City,
            command.State,
            command.Description,
            now,
            command.OwnerId);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var shop = created.Value;
        if (await shops.SlugExistsAsync(shop.Slug.Value, cancellationToken))
        {
            return ShopErrors.SlugAlreadyTaken;
        }

        shops.Add(shop);

        // Vai para o Outbox no mesmo SaveChanges da loja: as duas gravações acontecem juntas ou nenhuma.
        publisher.Publish(ShopIntegrationEvents.Registered(shop, now));
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DuplicateKeyException)
        {
            // Outro cadastro com o mesmo slug chegou entre a checagem e o insert (índice único no banco).
            return ShopErrors.SlugAlreadyTaken;
        }

        return shop.Id.Value;
    }
}
