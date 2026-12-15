using BuildingBlocks.Application;
using BuildingBlocks.SharedKernel;
using Cart.Application.Abstractions;
using Cart.Domain.Carts;
using Cart.Domain.Shipping;

namespace Cart.Application.UseCases.Shipping;

/// <summary>Efeito do ShippingRateChanged: atualiza a cópia do frete da loja, se a revisão for mais nova.</summary>
public sealed record ApplyShippingRateCommand(Guid ShopId, decimal Fee, string Currency, int Revision) : ICommand;

/// <summary>
/// Idempotente pela revisão (como a cópia das ofertas): evento velho ou repetido não muda nada. Duas revisões ao mesmo
/// tempo colidem no banco e a segunda é reentregue.
/// </summary>
public sealed class ApplyShippingRateHandler(
    ICartShopRateRepository rates,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<ApplyShippingRateCommand>
{
    public async Task<Result> Handle(ApplyShippingRateCommand command, CancellationToken cancellationToken)
    {
        var incoming = CartShopRate.Create(command.ShopId, command.Fee, command.Currency, command.Revision, clock.GetUtcNow());
        if (incoming.IsFailure)
        {
            // O Shipping só aceita frete de 0 a 500 em reais: um evento assim é bug de contrato e vai para a dead-letter.
            return Result.Failure(incoming.Error);
        }

        var existing = await rates.FindAsync(command.ShopId, cancellationToken);
        if (existing is null)
        {
            rates.Add(incoming.Value);
        }
        else if (!existing.ApplyIfNewer(incoming.Value))
        {
            return Result.Success();
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>O frete de cada loja: a cópia, se houver; senão o padrão.</summary>
public static class ShopFees
{
    public static async Task<Func<Guid, Money>> LoadAsync(
        ICartShopRateRepository rates,
        IEnumerable<Guid> shopIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rates);
        var known = await rates.FindManyAsync([.. shopIds.Distinct()], cancellationToken);
        return shopId => known.TryGetValue(shopId, out var rate) ? rate.Fee : ShippingFees.Default;
    }
}
