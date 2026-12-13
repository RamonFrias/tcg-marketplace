using BuildingBlocks.Application;
using BuildingBlocks.SharedKernel;
using Cart.Application.Abstractions;

namespace Cart.Application.UseCases.Carts;

/// <summary>Efeito do OrderConfirmed: as ofertas compradas saem do carrinho e o checkout é encerrado.</summary>
public sealed record CompleteCheckoutCommand(Guid MessageId, Guid CustomerId, Guid OrderId, IReadOnlyCollection<Guid> PurchasedListingIds) : ICommand;

/// <summary>Efeito do OrderCancelled: o carrinho destrava como estava.</summary>
public sealed record ReleaseCheckoutCommand(Guid MessageId, Guid CustomerId, Guid OrderId) : ICommand;

/// <summary>
/// Fim do checkout visto pelo carrinho (ADR 0016). Idempotente pelo Inbox e pelo estado: evento repetido ou de um
/// checkout antigo não muda nada. Colisão com o cliente mexendo no carrinho ao mesmo tempo sobe como exceção e a
/// mensagem é reentregue.
/// </summary>
public sealed class CompleteCheckoutHandler(
    ICartRepository carts,
    IInbox inbox,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<CompleteCheckoutCommand>
{
    public const string Consumer = "cart.order-confirmed";

    public async Task<Result> Handle(CompleteCheckoutCommand command, CancellationToken cancellationToken)
    {
        if (await inbox.HasProcessedAsync(command.MessageId, Consumer, cancellationToken))
        {
            return Result.Success();
        }

        var cart = await carts.FindAsync(command.CustomerId, cancellationToken);
        cart?.CompleteCheckout(command.OrderId, command.PurchasedListingIds ?? [], clock.GetUtcNow());
        inbox.MarkProcessed(command.MessageId, Consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public sealed class ReleaseCheckoutHandler(
    ICartRepository carts,
    IInbox inbox,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<ReleaseCheckoutCommand>
{
    public const string Consumer = "cart.order-cancelled";

    public async Task<Result> Handle(ReleaseCheckoutCommand command, CancellationToken cancellationToken)
    {
        if (await inbox.HasProcessedAsync(command.MessageId, Consumer, cancellationToken))
        {
            return Result.Success();
        }

        var cart = await carts.FindAsync(command.CustomerId, cancellationToken);
        cart?.ReleaseCheckout(command.OrderId, clock.GetUtcNow());
        inbox.MarkProcessed(command.MessageId, Consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
