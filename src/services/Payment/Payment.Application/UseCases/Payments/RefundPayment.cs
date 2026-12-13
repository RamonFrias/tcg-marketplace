using BuildingBlocks.Application;
using BuildingBlocks.SharedKernel;
using Payment.Domain.Payments;

namespace Payment.Application.UseCases.Payments;

/// <summary>Efeito do OrderCancelled: estorna a cobrança aprovada do pedido (compensação da saga, ADR 0016).</summary>
public sealed record RefundPaymentCommand(Guid MessageId, Guid OrderId, Guid CustomerId) : ICommand;

/// <summary>
/// O pedido pode ser cancelado depois de cobrado: a aprovação chegou atrasada (depois do prazo da saga) ou a confirmação
/// falhou. Aqui a cobrança é estornada. Se o cancelamento chegou antes do pedido de cobrança, fica registrado um
/// pagamento recusado (Payment.OrderCancelled), para a cobrança atrasada não acontecer. Repetição não estorna duas vezes.
/// </summary>
public sealed class RefundPaymentHandler(
    IPaymentRepository payments,
    IInbox inbox,
    IIntegrationEventPublisher publisher,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<RefundPaymentCommand>
{
    public const string Consumer = "payment.order-cancelled";

    public async Task<Result> Handle(RefundPaymentCommand command, CancellationToken cancellationToken)
    {
        if (await inbox.HasProcessedAsync(command.MessageId, Consumer, cancellationToken))
        {
            return Result.Success();
        }

        if (command.OrderId == Guid.Empty)
        {
            return Result.Failure(Error.Validation("Payment.OrderRequired", "OrderCancelled sem o id do pedido."));
        }

        var now = clock.GetUtcNow();
        var payment = await payments.FindByOrderAsync(command.OrderId, cancellationToken);
        if (payment is null)
        {
            payments.Add(OrderPayment.VoidBeforeCharge(command.OrderId, command.CustomerId, now));
        }
        else if (payment.Refund(now))
        {
            publisher.Publish(PaymentIntegrationEvents.Refunded(payment, now));
        }

        // Corrida com a cobrança atrasada: os dois gravam no índice único do pedido; o segundo lança e é reentregue.
        inbox.MarkProcessed(command.MessageId, Consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
