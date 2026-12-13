using BuildingBlocks.SharedKernel;

namespace Ordering.Domain.Orders;

/// <summary>O id do pedido é o id do checkout que o Cart abriu: o cliente acompanha o pedido pelo mesmo id.</summary>
public readonly record struct OrderId(Guid Value)
{
    public override string ToString() => Value.ToString();
}

public enum OrderStatus
{
    /// <summary>Saga em andamento: reserva de estoque e pagamento.</summary>
    Pending = 1,

    /// <summary>Estoque reservado e pagamento aprovado.</summary>
    Confirmed = 2,

    /// <summary>Faltou estoque, o pagamento foi recusado ou um passo não respondeu a tempo.</summary>
    Cancelled = 3,
}

/// <summary>Um item do pedido: a oferta, a loja, a quantidade e o preço que o cliente viu.</summary>
public sealed class OrderLine
{
    internal OrderLine(Guid listingId, Guid shopId, Guid cardId, int quantity, Money unitPrice)
    {
        ListingId = listingId;
        ShopId = shopId;
        CardId = cardId;
        Quantity = quantity;
        UnitPrice = unitPrice;
    }

    private OrderLine(Guid listingId, Guid shopId, Guid cardId, int quantity)
    {
        ListingId = listingId;
        ShopId = shopId;
        CardId = cardId;
        Quantity = quantity;
        UnitPrice = Money.Zero();
    }

    public Guid ListingId { get; private set; }

    public Guid ShopId { get; private set; }

    public Guid CardId { get; private set; }

    public int Quantity { get; private set; }

    public Money UnitPrice { get; private set; }

    public Money Subtotal => UnitPrice.Multiply(Quantity);
}

/// <summary>O frete de uma loja do pedido.</summary>
public sealed class OrderShipping
{
    internal OrderShipping(Guid shopId, Money fee)
    {
        ShopId = shopId;
        Fee = fee;
    }

    private OrderShipping(Guid shopId)
    {
        ShopId = shopId;
        Fee = Money.Zero();
    }

    public Guid ShopId { get; private set; }

    public Money Fee { get; private set; }
}

/// <summary>Dados do checkout que viram pedido (vêm do CheckoutRequested do Cart).</summary>
public sealed record PlaceOrderData(
    Guid OrderId,
    Guid CustomerId,
    string CustomerEmail,
    string PaymentMethod,
    IReadOnlyList<(Guid ListingId, Guid ShopId, Guid CardId, int Quantity, decimal UnitPrice)> Items,
    IReadOnlyList<(Guid ShopId, decimal Fee)> Shipping,
    decimal Total,
    string Currency);

/// <summary>A parte do pedido de uma loja (visão calculada das linhas e do frete).</summary>
public sealed record SubOrder(Guid ShopId, IReadOnlyList<OrderLine> Lines, Money ShippingFee, Money Total);

/// <summary>
/// Pedido do checkout (ADR 0016). Nasce pendente e a saga leva a um de dois finais: confirmado ou cancelado. Cada passo
/// só muda o pedido uma vez; respostas repetidas ou atrasadas não mudam nada (os métodos devolvem falso).
/// </summary>
public sealed class Order : AggregateRoot<OrderId>
{
    public const int MaxLines = 100;
    public const int MaxEmailLength = 320;
    public const int MaxReasonLength = 100;
    public const int MaxMessageLength = 500;
    public const int MaxAuthorizationLength = 40;

    private static readonly string[] Methods = ["card", "pix"];

    private readonly List<OrderLine> _lines = [];
    private readonly List<OrderShipping> _shipping = [];

    private Order(OrderId id, Guid customerId, string customerEmail, string paymentMethod, DateTimeOffset placedAt)
        : base(id)
    {
        CustomerId = customerId;
        CustomerEmail = customerEmail;
        PaymentMethod = paymentMethod;
        PlacedAt = placedAt;
        UpdatedAt = placedAt;
        Status = OrderStatus.Pending;
        Total = Money.Zero();
    }

    public Guid CustomerId { get; private set; }

    public string CustomerEmail { get; private set; }

    /// <summary>Código da forma de pagamento: card ou pix.</summary>
    public string PaymentMethod { get; private set; }

    public OrderStatus Status { get; private set; }

    public Money Total { get; private set; }

    public IReadOnlyList<OrderLine> Lines => _lines.AsReadOnly();

    public IReadOnlyList<OrderShipping> Shipping => _shipping.AsReadOnly();

    public DateTimeOffset PlacedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Até quando o Inventory segura o estoque (preenchido quando a reserva é aceita).</summary>
    public DateTimeOffset? StockReservedUntil { get; private set; }

    public Guid? PaymentId { get; private set; }

    public string? AuthorizationCode { get; private set; }

    /// <summary>Código do motivo do cancelamento (Inventory.*, Payment.* ou Ordering.*).</summary>
    public string? CancelReason { get; private set; }

    public string? CancelMessage { get; private set; }

    public int Revision { get; private set; }

    public bool IsStockReserved => StockReservedUntil is not null;

    public IReadOnlyList<SubOrder> SubOrders =>
        [.. _lines.GroupBy(line => line.ShopId).Select(group =>
        {
            var fee = _shipping.FirstOrDefault(s => s.ShopId == group.Key)?.Fee ?? Money.Zero();
            var total = group.Aggregate(fee, (sum, line) => sum.Add(line.Subtotal));
            return new SubOrder(group.Key, [.. group], fee, total);
        })];

    public static Result<Order> Place(PlaceOrderData data, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(data);

        var invalid = Validate(data);
        if (invalid is not null)
        {
            return invalid;
        }

        var order = new Order(new OrderId(data.OrderId), data.CustomerId, data.CustomerEmail.Trim(), data.PaymentMethod.Trim().ToLowerInvariant(), now);
        order._lines.AddRange(data.Items.Select(item =>
            new OrderLine(item.ListingId, item.ShopId, item.CardId, item.Quantity, Money.Brl(item.UnitPrice))));
        order._shipping.AddRange(data.Shipping.Select(s => new OrderShipping(s.ShopId, Money.Brl(s.Fee))));
        order.Total = Money.Brl(data.Total);
        order.Revision = 1;
        return order;
    }

    /// <summary>O Inventory reservou o estoque. Falso se o pedido não está mais esperando a reserva.</summary>
    public bool MarkStockReserved(DateTimeOffset until, DateTimeOffset now)
    {
        if (Status != OrderStatus.Pending || IsStockReserved)
        {
            return false;
        }

        StockReservedUntil = until;
        Touch(now);
        return true;
    }

    /// <summary>Pagamento aprovado. Só confirma pedido pendente com o estoque reservado.</summary>
    public bool Confirm(Guid paymentId, string authorizationCode, DateTimeOffset now)
    {
        if (Status != OrderStatus.Pending || !IsStockReserved)
        {
            return false;
        }

        Status = OrderStatus.Confirmed;
        PaymentId = paymentId;
        AuthorizationCode = Cut(authorizationCode, MaxAuthorizationLength);
        Touch(now);
        return true;
    }

    /// <summary>Cancela o pedido pendente com o motivo. Falso se ele já terminou.</summary>
    public bool Cancel(string reason, string message, DateTimeOffset now)
    {
        if (Status != OrderStatus.Pending)
        {
            return false;
        }

        Status = OrderStatus.Cancelled;
        CancelReason = Cut(reason, MaxReasonLength);
        CancelMessage = Cut(message, MaxMessageLength);
        Touch(now);
        return true;
    }

    private static Error? Validate(PlaceOrderData data)
    {
        if (data.OrderId == Guid.Empty || data.CustomerId == Guid.Empty || string.IsNullOrWhiteSpace(data.CustomerEmail)
            || data.CustomerEmail.Trim().Length > MaxEmailLength)
        {
            return OrderErrors.InvalidCheckout;
        }

        if (!Methods.Contains(data.PaymentMethod?.Trim().ToLowerInvariant()) || data.Currency != Money.Brazil)
        {
            return OrderErrors.InvalidCheckout;
        }

        var items = data.Items ?? [];
        var shipping = data.Shipping ?? [];
        var badItem = items.Count is 0 or > MaxLines
            || items.Any(i => i.ListingId == Guid.Empty || i.ShopId == Guid.Empty || i.CardId == Guid.Empty || i.Quantity < 1 || i.UnitPrice <= 0)
            || items.Select(i => i.ListingId).Distinct().Count() != items.Count;
        var shops = items.Select(i => i.ShopId).ToHashSet();
        var badShipping = shipping.Any(s => s.Fee < 0)
            || shipping.Select(s => s.ShopId).Distinct().Count() != shipping.Count
            || !shops.SetEquals(shipping.Select(s => s.ShopId));
        if (badItem || badShipping)
        {
            return OrderErrors.InvalidCheckout;
        }

        var expected = items.Sum(i => i.UnitPrice * i.Quantity) + shipping.Sum(s => s.Fee);
        return expected == data.Total && data.Total <= Money.MaxAmount ? null : OrderErrors.TotalMismatch;
    }

    private static string Cut(string value, int max)
    {
        var text = (value ?? string.Empty).Trim();
        return text.Length <= max ? text : text[..max];
    }

    private void Touch(DateTimeOffset now)
    {
        UpdatedAt = now;
        Revision++;
    }
}

public static class OrderErrors
{
    public static readonly Error InvalidCheckout = Error.Validation(
        "Ordering.InvalidCheckout",
        $"Checkout inválido: cliente, e-mail, forma de pagamento (card ou pix), de 1 a {Order.MaxLines} ofertas sem repetição e frete de cada loja.");

    public static readonly Error TotalMismatch =
        Error.Validation("Ordering.TotalMismatch", "O total do checkout não bate com os itens e o frete.");

    public static readonly Error NotFound = Error.NotFound("Ordering.NotFound", "Pedido não encontrado.");

    public static readonly Error ReservationTimeout =
        Error.Failure("Ordering.ReservationTimeout", "O estoque não respondeu a tempo.");

    public static readonly Error PaymentTimeout =
        Error.Failure("Ordering.PaymentTimeout", "O pagamento não respondeu a tempo.");
}
