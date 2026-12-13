namespace BuildingBlocks.Contracts.Payment;

/// <summary>
/// O Ordering pede a cobrança do pedido (passo da saga do checkout, ADR 0016). O Payment responde com
/// <see cref="PaymentApproved"/> ou <see cref="PaymentFailed"/>; cobra no máximo uma vez por pedido.
/// </summary>
/// <param name="Method">"card" ou "pix".</param>
/// <param name="CardToken">Token do cartão simulado (nunca o número). Só no método "card".</param>
public sealed record PaymentRequested(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid OrderId,
    Guid CustomerId,
    decimal Amount,
    string Currency,
    string Method,
    string? CardToken) : IIntegrationEvent;

/// <summary>O pagamento do pedido foi aprovado.</summary>
public sealed record PaymentApproved(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid OrderId,
    Guid PaymentId,
    decimal Amount,
    string Currency,
    string Method,
    string AuthorizationCode) : IIntegrationEvent;

/// <summary>
/// A cobrança aprovada foi estornada porque o pedido foi cancelado (compensação da saga, ADR 0016). O Notification avisa
/// o cliente.
/// </summary>
public sealed record PaymentRefunded(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid OrderId,
    Guid PaymentId,
    Guid CustomerId,
    decimal Amount,
    string Currency) : IIntegrationEvent;

/// <summary>O pagamento do pedido foi recusado. <see cref="Reason"/> é o código (ex.: Payment.CardDeclined).</summary>
public sealed record PaymentFailed(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid OrderId,
    Guid PaymentId,
    string Reason,
    string Message) : IIntegrationEvent;
