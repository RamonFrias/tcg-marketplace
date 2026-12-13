using BuildingBlocks.Application;
using BuildingBlocks.Contracts;
using BuildingBlocks.Contracts.Payment;
using BuildingBlocks.SharedKernel;
using Payment.Domain.Payments;

namespace Payment.Application.UseCases.Payments;

public interface IPaymentRepository
{
    Task<OrderPayment?> FindByOrderAsync(Guid orderId, CancellationToken cancellationToken);

    void Add(OrderPayment payment);
}

/// <summary>Efeito do PaymentRequested do Ordering.</summary>
public sealed record ProcessPaymentCommand(
    Guid MessageId,
    Guid OrderId,
    Guid CustomerId,
    decimal Amount,
    string Currency,
    string Method,
    string? CardToken) : ICommand;

/// <summary>
/// Cobra o pedido e publica o resultado (Outbox), no mesmo SaveChanges da marca do Inbox.
/// - Mensagem repetida (mesmo id): ignorada pelo Inbox.
/// - Outro pedido de cobrança do mesmo pedido (ex.: a saga pediu de novo): não cobra de novo; publica outra vez o
///   resultado já registrado, para quem pediu receber a resposta.
/// - Duas entregas simultâneas: a segunda esbarra no índice único do pedido (ou na chave do Inbox) e a exceção sobe;
///   na reentrega, cai num dos casos acima.
/// </summary>
public sealed class ProcessPaymentHandler(
    IPaymentRepository payments,
    IInbox inbox,
    IIntegrationEventPublisher publisher,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<ProcessPaymentCommand>
{
    public const string Consumer = "payment.payment-requested";

    public async Task<Result> Handle(ProcessPaymentCommand command, CancellationToken cancellationToken)
    {
        if (await inbox.HasProcessedAsync(command.MessageId, Consumer, cancellationToken))
        {
            return Result.Success();
        }

        if (command.OrderId == Guid.Empty)
        {
            // Única entrada inválida que vai para a dead-letter: sem o pedido não há a quem responder (ADR 0015).
            // Repetir o pedido de cobrança devolve o resultado gravado, mesmo que o pedido novo traga outros dados.
            return Result.Failure(Error.Validation("Payment.OrderRequired", "PaymentRequested sem o id do pedido."));
        }

        var now = clock.GetUtcNow();
        var payment = await payments.FindByOrderAsync(command.OrderId, cancellationToken);
        if (payment is null)
        {
            payment = OrderPayment.Process(
                command.OrderId,
                command.CustomerId,
                command.Amount,
                command.Currency,
                command.Method,
                command.CardToken,
                now);
            payments.Add(payment);
        }

        publisher.Publish(PaymentIntegrationEvents.Outcome(payment, now));
        inbox.MarkProcessed(command.MessageId, Consumer);

        // Duas entregas ao mesmo tempo: a segunda esbarra no índice único (pedido) ou na chave do Inbox e lança
        // DuplicateKeyException. A exceção sobe de propósito: a mensagem volta para a fila e, na reentrega, cai no
        // Inbox ou no pagamento já gravado, que é republicado sem cobrar de novo.
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public sealed record PaymentResponse(
    Guid Id,
    Guid OrderId,
    decimal Amount,
    string Currency,
    string Method,
    string Status,
    string? AuthorizationCode,
    string? DeclineReason,
    string? DeclineMessage,
    DateTimeOffset ProcessedAt);

/// <summary>O pagamento de um pedido. Só o cliente do pedido (ou admin) vê; para os outros, não existe (404).</summary>
public sealed record GetPaymentByOrderQuery(Guid OrderId, Actor Actor) : IQuery<PaymentResponse>;

public sealed class GetPaymentByOrderHandler(IPaymentRepository payments) : IQueryHandler<GetPaymentByOrderQuery, PaymentResponse>
{
    public async Task<Result<PaymentResponse>> Handle(GetPaymentByOrderQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var payment = await payments.FindByOrderAsync(query.OrderId, cancellationToken);
        if (payment is null || !query.Actor.CanManage(payment.CustomerId))
        {
            return PaymentErrors.NotFound;
        }

        return new PaymentResponse(
            payment.Id.Value,
            payment.OrderId,
            payment.Amount.Amount,
            payment.Amount.Currency,
            payment.Method.Code(),
            payment.Status == PaymentStatus.Approved ? "approved" : "declined",
            payment.AuthorizationCode,
            payment.DeclineReason,
            payment.DeclineMessage,
            payment.ProcessedAt);
    }
}

/// <summary>Traduz o pagamento para o contrato público (aprovado ou recusado).</summary>
public static class PaymentIntegrationEvents
{
    public static IIntegrationEvent Outcome(OrderPayment payment, DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(payment);

        var eventId = Guid.CreateVersion7(occurredAt);
        return payment.Status == PaymentStatus.Approved
            ? new PaymentApproved(
                eventId,
                occurredAt,
                payment.OrderId,
                payment.Id.Value,
                payment.Amount.Amount,
                payment.Amount.Currency,
                payment.Method.Code(),
                payment.AuthorizationCode!)
            : new PaymentFailed(
                eventId,
                occurredAt,
                payment.OrderId,
                payment.Id.Value,
                payment.Status == PaymentStatus.Refunded ? PaymentErrors.Refunded.Code : payment.DeclineReason!,
                payment.Status == PaymentStatus.Refunded ? PaymentErrors.Refunded.Message : payment.DeclineMessage ?? string.Empty);
    }

    public static PaymentRefunded Refunded(OrderPayment payment, DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(payment);
        return new PaymentRefunded(
            Guid.CreateVersion7(occurredAt),
            occurredAt,
            payment.OrderId,
            payment.Id.Value,
            payment.CustomerId,
            payment.Amount.Amount,
            payment.Amount.Currency);
    }
}
