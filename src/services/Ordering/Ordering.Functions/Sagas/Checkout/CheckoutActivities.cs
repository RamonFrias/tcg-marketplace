using BuildingBlocks.Application;
using BuildingBlocks.SharedKernel;
using Microsoft.Azure.Functions.Worker;
using Ordering.Application.UseCases.Orders;

namespace Ordering.Functions.Sagas.Checkout;

public sealed record RecordStockInput(Guid OrderId, DateTimeOffset ExpiresAt);

public sealed record RequestPaymentInput(Guid OrderId, string? CardToken);

public sealed record ConfirmInput(Guid OrderId, Guid PaymentId, string AuthorizationCode);

public sealed record CancelInput(Guid OrderId, string Reason, string Message);

/// <summary>
/// Activities da saga: cada uma só chama o handler do Application. Podem rodar mais de uma vez (retry, replay); os
/// handlers olham o estado do pedido e não repetem o efeito. Falha vira exceção para o Durable tentar de novo.
/// </summary>
public sealed class CheckoutActivities(
    ICommandHandler<RequestStockReservationCommand> requestStock,
    ICommandHandler<RecordStockReservedCommand> recordStock,
    ICommandHandler<RequestPaymentCommand> requestPayment,
    ICommandHandler<ConfirmOrderCommand> confirm,
    ICommandHandler<CancelOrderCommand> cancel)
{
    public const string RequestStock = "CheckoutRequestStock";
    public const string RecordStockReserved = "CheckoutRecordStockReserved";
    public const string RequestPayment = "CheckoutRequestPayment";
    public const string Confirm = "CheckoutConfirm";
    public const string Cancel = "CheckoutCancel";

    [Function(RequestStock)]
    public Task<bool> RunRequestStock([ActivityTrigger] Guid orderId, CancellationToken cancellationToken) =>
        Ensure(requestStock.Handle(new RequestStockReservationCommand(orderId), cancellationToken));

    [Function(RecordStockReserved)]
    public Task<bool> RunRecordStockReserved([ActivityTrigger] RecordStockInput input, CancellationToken cancellationToken) =>
        Ensure(recordStock.Handle(new RecordStockReservedCommand(input.OrderId, input.ExpiresAt), cancellationToken));

    [Function(RequestPayment)]
    public Task<bool> RunRequestPayment([ActivityTrigger] RequestPaymentInput input, CancellationToken cancellationToken) =>
        Ensure(requestPayment.Handle(new RequestPaymentCommand(input.OrderId, input.CardToken), cancellationToken));

    [Function(Confirm)]
    public Task<bool> RunConfirm([ActivityTrigger] ConfirmInput input, CancellationToken cancellationToken) =>
        Ensure(confirm.Handle(new ConfirmOrderCommand(input.OrderId, input.PaymentId, input.AuthorizationCode), cancellationToken));

    [Function(Cancel)]
    public Task<bool> RunCancel([ActivityTrigger] CancelInput input, CancellationToken cancellationToken) =>
        Ensure(cancel.Handle(new CancelOrderCommand(input.OrderId, input.Reason, input.Message), cancellationToken));

    private static async Task<bool> Ensure(Task<Result> step)
    {
        var result = await step;
        return result.IsSuccess
            ? true
            : throw new InvalidOperationException($"Passo da saga falhou: {result.Error.Code} - {result.Error.Message}");
    }
}
