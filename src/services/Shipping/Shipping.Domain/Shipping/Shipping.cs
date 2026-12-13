using BuildingBlocks.SharedKernel;

namespace Shipping.Domain.Shipping;

/// <summary>
/// Frete fixo de uma loja (ADR 0017): um valor por pedido, qualquer que seja o tamanho. A loja chega pelo ShopRegistered
/// do Store, com o dono; enquanto o lojista não define, vale o padrão de R$ 15,00.
/// </summary>
public sealed class ShopShipping : AggregateRoot<Guid>
{
    public const decimal MaxFee = 500m;

    /// <summary>Frete padrão. É o mesmo do Cart (ADR 0014), usado lá enquanto a cópia não chega.</summary>
    public static readonly Money DefaultFee = Money.Brl(15m);

    private ShopShipping(Guid id, Guid? ownerId, DateTimeOffset updatedAt)
        : base(id)
    {
        OwnerId = ownerId;
        UpdatedAt = updatedAt;
        Fee = DefaultFee;
    }

    public Guid ShopId => Id;

    /// <summary>Dono da loja (do Store). Só ele, ou um admin, muda o frete e despacha os envios.</summary>
    public Guid? OwnerId { get; private set; }

    public Money Fee { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Cresce a cada mudança de frete; vai no ShippingRateChanged e é o token de concorrência.</summary>
    public int Revision { get; private set; }

    public static ShopShipping Register(Guid shopId, Guid? ownerId, DateTimeOffset now) =>
        shopId == Guid.Empty
            ? throw new ArgumentException("A loja precisa do id.", nameof(shopId))
            : new ShopShipping(shopId, ownerId, now);

    /// <summary>
    /// O ShopRegistered chegou de novo (ou com o dono): atualiza o dono. Um evento sem dono não apaga o dono já conhecido
    /// (evento antigo, de antes de as lojas terem dono).
    /// </summary>
    public void UpdateOwner(Guid? ownerId, DateTimeOffset now)
    {
        if (ownerId is null || OwnerId == ownerId)
        {
            return;
        }

        OwnerId = ownerId;
        UpdatedAt = now;
    }

    /// <summary>Define o frete fixo, de R$ 0,00 (grátis) a R$ 500,00. Falso se o valor já era esse.</summary>
    public Result<bool> SetFee(decimal fee, DateTimeOffset now)
    {
        if (fee < 0 || fee > MaxFee || decimal.Round(fee, 2) != fee)
        {
            return ShippingErrors.InvalidFee;
        }

        if (Fee.Amount == fee)
        {
            return false;
        }

        Fee = Money.Brl(fee);
        UpdatedAt = now;
        Revision++;
        return true;
    }
}

public readonly record struct ShipmentId(Guid Value)
{
    public static ShipmentId New() => new(Guid.CreateVersion7());

    public override string ToString() => Value.ToString();
}

public enum ShipmentStatus
{
    /// <summary>Pedido confirmado, esperando o lojista despachar.</summary>
    AwaitingShipment = 1,

    /// <summary>Despachado, com código de rastreio.</summary>
    Shipped = 2,
}

/// <summary>
/// O envio de uma loja para um pedido confirmado (um por subpedido). Nasce do OrderConfirmed e o lojista despacha
/// informando o rastreio. Sem endereço por enquanto: nenhum serviço tem endereço ainda (ADR 0016).
/// </summary>
public sealed class Shipment : AggregateRoot<ShipmentId>
{
    public const int MaxEmailLength = 320;
    public const int MaxTrackingLength = 40;

    private Shipment(
        ShipmentId id,
        Guid orderId,
        Guid shopId,
        Guid customerId,
        string customerEmail,
        int itemCount,
        DateTimeOffset createdAt)
        : base(id)
    {
        OrderId = orderId;
        ShopId = shopId;
        CustomerId = customerId;
        CustomerEmail = customerEmail;
        ItemCount = itemCount;
        CreatedAt = createdAt;
        Status = ShipmentStatus.AwaitingShipment;
        Fee = Money.Zero();
    }

    public Guid OrderId { get; private set; }

    public Guid ShopId { get; private set; }

    public Guid CustomerId { get; private set; }

    public string CustomerEmail { get; private set; }

    /// <summary>Unidades no pacote (soma das quantidades do subpedido).</summary>
    public int ItemCount { get; private set; }

    /// <summary>O frete que o cliente pagou por esta loja.</summary>
    public Money Fee { get; private set; }

    public ShipmentStatus Status { get; private set; }

    public string? TrackingCode { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ShippedAt { get; private set; }

    public int Revision { get; private set; }

    public static Result<Shipment> Create(
        Guid orderId,
        Guid shopId,
        Guid customerId,
        string customerEmail,
        int itemCount,
        decimal fee,
        DateTimeOffset now)
    {
        var email = (customerEmail ?? string.Empty).Trim();
        var money = Money.Create(fee, Money.Brazil);
        if (orderId == Guid.Empty || shopId == Guid.Empty || customerId == Guid.Empty || email.Length is 0 or > MaxEmailLength
            || itemCount < 1 || money.IsFailure)
        {
            return ShippingErrors.InvalidShipment;
        }

        return new Shipment(ShipmentId.New(), orderId, shopId, customerId, email, itemCount, now) { Fee = money.Value, Revision = 1 };
    }

    /// <summary>Despacha com o código de rastreio. Só uma vez.</summary>
    public Result Ship(string trackingCode, DateTimeOffset now)
    {
        var code = (trackingCode ?? string.Empty).Trim().ToUpperInvariant();
        if (code.Length is 0 or > MaxTrackingLength)
        {
            return Result.Failure(ShippingErrors.InvalidTrackingCode);
        }

        if (Status == ShipmentStatus.Shipped)
        {
            return Result.Failure(ShippingErrors.AlreadyShipped);
        }

        Status = ShipmentStatus.Shipped;
        TrackingCode = code;
        ShippedAt = now;
        Revision++;
        return Result.Success();
    }
}

public static class ShippingErrors
{
    public static readonly Error InvalidFee =
        Error.Validation("Shipping.InvalidFee", $"O frete vai de R$ 0,00 a R$ {ShopShipping.MaxFee:0.00}, com até dois decimais.");

    public static readonly Error UnknownShop = Error.NotFound(
        "Shipping.UnknownShop",
        "A loja não existe ou ainda não chegou ao Shipping. Se acabou de ser cadastrada, tente em alguns segundos.");

    public static readonly Error NotShopOwner =
        Error.Forbidden("Shipping.NotShopOwner", "Só o dono da loja (ou um admin) pode mudar o frete e despachar os envios.");

    public static readonly Error InvalidShipment = Error.Validation("Shipping.InvalidShipment", "Subpedido confirmado sem os dados do envio.");

    public static readonly Error InvalidTrackingCode =
        Error.Validation("Shipping.InvalidTrackingCode", $"Informe o código de rastreio (até {Shipment.MaxTrackingLength} caracteres).");

    public static readonly Error AlreadyShipped = Error.Conflict("Shipping.AlreadyShipped", "O envio já foi despachado.");

    public static readonly Error ShipmentNotFound = Error.NotFound("Shipping.ShipmentNotFound", "Envio não encontrado.");

    public static readonly Error ConcurrentChange =
        Error.Conflict("Shipping.ConcurrentChange", "O registro mudou em outra operação ao mesmo tempo; leia de novo e repita.");
}
