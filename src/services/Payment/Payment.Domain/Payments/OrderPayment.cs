using BuildingBlocks.SharedKernel;

namespace Payment.Domain.Payments;

public readonly record struct PaymentId(Guid Value)
{
    public static PaymentId New() => new(Guid.CreateVersion7());

    public override string ToString() => Value.ToString();
}

public enum PaymentMethod
{
    Card = 1,
    Pix = 2,
}

public enum PaymentStatus
{
    Approved = 1,
    Declined = 2,

    /// <summary>Aprovado e depois estornado, porque o pedido foi cancelado (compensação da saga, ADR 0016).</summary>
    Refunded = 3,
}

public static class PaymentMethods
{
    public static bool TryParse(string? value, out PaymentMethod method)
    {
        switch ((value ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "card":
                method = PaymentMethod.Card;
                return true;
            case "pix":
                method = PaymentMethod.Pix;
                return true;
            default:
                method = default;
                return false;
        }
    }

    public static string Code(this PaymentMethod method) => method == PaymentMethod.Card ? "card" : "pix";
}

/// <summary>Resposta do gateway simulado: aprovado com código de autorização, ou recusado com o motivo.</summary>
public sealed record GatewayDecision(bool Approved, string? AuthorizationCode, Error? Reason)
{
    public static GatewayDecision Approve(string authorizationCode) => new(true, authorizationCode, null);

    public static GatewayDecision Decline(Error reason) => new(false, null, reason);
}

/// <summary>
/// Gateway de pagamento simulado (decisão do projeto: nada de gateway real). Regras fixas para dar para testar
/// os dois caminhos da saga pelo token do cartão:
/// - Pix: sempre aprovado;
/// - cartão "tok_recusado": recusado; "tok_sem_saldo": sem saldo; acima de <see cref="CardLimit"/>: limite;
/// - qualquer outro token: aprovado.
/// </summary>
public static class SimulatedGateway
{
    public const string DeclinedToken = "tok_recusado";
    public const string InsufficientFundsToken = "tok_sem_saldo";

    public static readonly Money CardLimit = Money.Brl(5_000m);

    public static GatewayDecision Decide(PaymentMethod method, Money amount, string? cardToken, Guid paymentId)
    {
        ArgumentNullException.ThrowIfNull(amount);
        // O fim do GUID v7 é aleatório; o começo é o relógio e se repete entre pagamentos do mesmo minuto.
        var code = paymentId.ToString("N")[^8..].ToUpperInvariant();

        if (method == PaymentMethod.Pix)
        {
            return GatewayDecision.Approve($"PIX-{code}");
        }

        return cardToken switch
        {
            null or "" => GatewayDecision.Decline(PaymentErrors.CardTokenRequired),
            DeclinedToken => GatewayDecision.Decline(PaymentErrors.CardDeclined),
            InsufficientFundsToken => GatewayDecision.Decline(PaymentErrors.InsufficientFunds),
            _ when amount.Amount > CardLimit.Amount => GatewayDecision.Decline(PaymentErrors.LimitExceeded),
            _ => GatewayDecision.Approve($"AUTH-{code}"),
        };
    }
}

/// <summary>
/// A cobrança de um pedido. No máximo uma por pedido (índice único em OrderId): pedido repetido devolve o resultado
/// já registrado, sem cobrar de novo. Nasce já decidida, porque o gateway simulado responde na hora.
/// </summary>
public sealed class OrderPayment : AggregateRoot<PaymentId>
{
    public const int MaxReasonLength = 100;
    public const int MaxMessageLength = 500;
    public const int MaxAuthorizationLength = 40;

    private OrderPayment(PaymentId id, Guid orderId, Guid customerId, Money amount, PaymentMethod method, DateTimeOffset processedAt)
        : base(id)
    {
        OrderId = orderId;
        CustomerId = customerId;
        Amount = amount;
        Method = method;
        ProcessedAt = processedAt;
    }

    // Usado pelo EF Core: o valor é um tipo complexo e não entra pelo construtor.
    private OrderPayment(PaymentId id)
        : base(id)
    {
        Amount = Money.Zero();
    }

    public Guid OrderId { get; private set; }

    public Guid CustomerId { get; private set; }

    public Money Amount { get; private set; }

    public PaymentMethod Method { get; private set; }

    public PaymentStatus Status { get; private set; }

    public string? AuthorizationCode { get; private set; }

    /// <summary>Código do motivo da recusa (ex.: Payment.CardDeclined).</summary>
    public string? DeclineReason { get; private set; }

    public string? DeclineMessage { get; private set; }

    public DateTimeOffset ProcessedAt { get; private set; }

    public DateTimeOffset? RefundedAt { get; private set; }

    /// <summary>
    /// O pedido foi cancelado antes de o Payment receber o pedido de cobrança (a saga desistiu por timeout). Fica
    /// registrado como recusado, para a cobrança atrasada não acontecer.
    /// </summary>
    public static OrderPayment VoidBeforeCharge(Guid orderId, Guid customerId, DateTimeOffset now)
    {
        if (orderId == Guid.Empty)
        {
            throw new ArgumentException("O pagamento precisa do pedido.", nameof(orderId));
        }

        return new OrderPayment(PaymentId.New(), orderId, customerId, Money.Zero(), PaymentMethod.Card, now).Decline(PaymentErrors.OrderCancelled);
    }

    /// <summary>
    /// Estorna a cobrança aprovada de um pedido cancelado. Falso se não havia o que estornar (recusado ou já estornado).
    /// O gateway simulado estorna na hora.
    /// </summary>
    public bool Refund(DateTimeOffset now)
    {
        if (Status != PaymentStatus.Approved)
        {
            return false;
        }

        Status = PaymentStatus.Refunded;
        RefundedAt = now;
        return true;
    }

    /// <summary>
    /// Processa o pedido de cobrança. Pedido inválido (valor, moeda ou forma) não vira exceção nem dead-letter: vira
    /// pagamento recusado, para a saga receber resposta e cancelar o pedido.
    /// </summary>
    public static OrderPayment Process(
        Guid orderId,
        Guid customerId,
        decimal amount,
        string currency,
        string method,
        string? cardToken,
        DateTimeOffset now)
    {
        if (orderId == Guid.Empty)
        {
            throw new ArgumentException("O pagamento precisa do pedido.", nameof(orderId));
        }

        var id = PaymentId.New();
        var money = Money.Create(amount, currency);
        var validMethod = PaymentMethods.TryParse(method, out var parsedMethod);
        var payment = new OrderPayment(
            id,
            orderId,
            customerId,
            money.IsSuccess ? money.Value : Money.Zero(),
            validMethod ? parsedMethod : PaymentMethod.Card,
            now);

        if (customerId == Guid.Empty)
        {
            // Sem cliente, ninguém além do admin enxergaria a cobrança: recusa e a saga cancela o pedido.
            return payment.Decline(PaymentErrors.InvalidCustomer);
        }

        if (!validMethod)
        {
            return payment.Decline(PaymentErrors.InvalidMethod);
        }

        if (money.IsFailure || money.Value.Currency != Money.Brazil || money.Value.Amount <= 0)
        {
            return payment.Decline(PaymentErrors.InvalidAmount);
        }

        var token = string.IsNullOrWhiteSpace(cardToken) ? null : cardToken.Trim();
        var decision = SimulatedGateway.Decide(parsedMethod, money.Value, token, id.Value);
        return decision.Approved ? payment.Approve(decision.AuthorizationCode!) : payment.Decline(decision.Reason!);
    }

    private OrderPayment Approve(string authorizationCode)
    {
        Status = PaymentStatus.Approved;
        AuthorizationCode = authorizationCode;
        return this;
    }

    private OrderPayment Decline(Error reason)
    {
        Status = PaymentStatus.Declined;
        DeclineReason = reason.Code;
        DeclineMessage = reason.Message;
        return this;
    }
}

public static class PaymentErrors
{
    public static readonly Error CardDeclined =
        Error.Failure("Payment.CardDeclined", "O cartão foi recusado pela operadora.");

    public static readonly Error InsufficientFunds =
        Error.Failure("Payment.InsufficientFunds", "Saldo ou limite insuficiente no cartão.");

    public static readonly Error LimitExceeded =
        Error.Failure("Payment.LimitExceeded", $"Pagamento com cartão acima de {SimulatedGateway.CardLimit} não é aceito.");

    public static readonly Error OrderCancelled =
        Error.Failure("Payment.OrderCancelled", "O pedido foi cancelado antes da cobrança.");

    public static readonly Error Refunded =
        Error.Failure("Payment.Refunded", "A cobrança foi estornada porque o pedido foi cancelado.");

    public static readonly Error CardTokenRequired =
        Error.Failure("Payment.CardTokenRequired", "Pagamento com cartão sem o token do cartão.");

    public static readonly Error InvalidMethod =
        Error.Failure("Payment.InvalidMethod", "Forma de pagamento inválida: use card ou pix.");

    public static readonly Error InvalidCustomer =
        Error.Failure("Payment.InvalidCustomer", "Pedido de pagamento sem o cliente.");

    public static readonly Error InvalidAmount =
        Error.Failure("Payment.InvalidAmount", "Valor do pagamento inválido (precisa ser positivo e em reais).");

    public static readonly Error NotFound =
        Error.NotFound("Payment.NotFound", "Pagamento não encontrado.");
}
