using Azure.Messaging.ServiceBus;
using BuildingBlocks.Application;
using BuildingBlocks.Contracts.Payment;
using BuildingBlocks.Functions;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using Payment.Application.UseCases.Payments;

namespace Payment.Functions.Messaging;

/// <summary>Consumidor do PaymentRequested do Ordering, na subscription "payment".</summary>
public sealed class PaymentConsumers(
    ICommandHandler<ProcessPaymentCommand> processPayment,
    ILogger<PaymentConsumers> logger)
{
    [Function("PaymentRequestedConsumer")]
    public Task OnPaymentRequested(
        [ServiceBusTrigger("payment-requested", "payment", Connection = "messaging", AutoCompleteMessages = false)]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        CancellationToken cancellationToken) =>
        IntegrationEventConsumer.HandleAsync<PaymentRequested>(
            message,
            actions,
            logger,
            (request, ct) => processPayment.Handle(
                new ProcessPaymentCommand(
                    request.EventId,
                    request.OrderId,
                    request.CustomerId,
                    request.Amount,
                    request.Currency,
                    request.Method,
                    request.CardToken),
                ct),
            cancellationToken);
}
