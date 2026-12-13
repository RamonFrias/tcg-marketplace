using BuildingBlocks.SharedKernel;

namespace Inventory.Domain.Reservations;

/// <summary>A reserva é do pedido: o id é o id do pedido no Ordering (uma reserva por pedido).</summary>
public readonly record struct ReservationId(Guid Value)
{
    public override string ToString() => Value.ToString();
}

public enum ReservationStatus
{
    /// <summary>Estoque tirado do disponível, esperando o pedido ser confirmado ou cancelado.</summary>
    Active = 1,

    /// <summary>Pedido confirmado: a saída do estoque é definitiva.</summary>
    Committed = 2,

    /// <summary>Pedido cancelado ou reserva vencida: o estoque voltou ao disponível.</summary>
    Released = 3,

    /// <summary>A reserva foi recusada (nada foi tirado). Fica registrada para responder igual se o pedido repetir.</summary>
    Rejected = 4,
}

/// <summary>Uma oferta reservada e a quantidade.</summary>
public sealed class ReservationLine
{
    internal ReservationLine(Guid listingId, int quantity)
    {
        ListingId = listingId;
        Quantity = quantity;
    }

    public Guid ListingId { get; private set; }

    public int Quantity { get; private set; }
}

/// <summary>
/// Reserva de estoque de um pedido (passo da saga do checkout, ADR 0016). Tudo ou nada: ou todas as ofertas do pedido
/// têm a quantidade e o preço esperados e são reservadas juntas, ou nada é reservado. Vence em <see cref="Ttl"/>.
/// </summary>
public sealed class StockReservation : AggregateRoot<ReservationId>
{
    public const int MaxLines = 100;
    public const int MaxReasonLength = 100;

    /// <summary>Tempo de vida da reserva (decisão do projeto: 20 minutos).</summary>
    public static readonly TimeSpan Ttl = TimeSpan.FromMinutes(20);

    private readonly List<ReservationLine> _lines = [];

    private StockReservation(ReservationId id, ReservationStatus status, DateTimeOffset createdAt, DateTimeOffset expiresAt)
        : base(id)
    {
        Status = status;
        CreatedAt = createdAt;
        ExpiresAt = expiresAt;
    }

    public IReadOnlyList<ReservationLine> Lines => _lines.AsReadOnly();

    public ReservationStatus Status { get; private set; }

    /// <summary>Código do motivo da recusa (só em <see cref="ReservationStatus.Rejected"/>).</summary>
    public string? RejectionReason { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    /// <summary>Token de concorrência otimista: o timer de vencimento e o cancelamento podem correr juntos.</summary>
    public int Revision { get; private set; }

    public Guid OrderId => Id.Value;

    /// <summary>Reserva aceita: as ofertas já tiveram o disponível reduzido pelo chamador, na mesma transação.</summary>
    public static StockReservation Reserve(Guid orderId, IEnumerable<(Guid ListingId, int Quantity)> lines, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var reservation = new StockReservation(Of(orderId), ReservationStatus.Active, now, now + Ttl);
        reservation._lines.AddRange(lines.Select(line => new ReservationLine(line.ListingId, line.Quantity)));
        return reservation;
    }

    /// <summary>Reserva recusada: guarda só o motivo, para uma repetição do pedido receber a mesma resposta.</summary>
    public static StockReservation Reject(Guid orderId, Error reason, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(reason);
        var reservation = new StockReservation(Of(orderId), ReservationStatus.Rejected, now, now)
        {
            RejectionReason = reason.Code.Length <= MaxReasonLength ? reason.Code : reason.Code[..MaxReasonLength],
            ClosedAt = now,
        };
        return reservation;
    }

    /// <summary>Pedido confirmado. Devolve falso se não havia o que efetivar (já efetivada, devolvida ou recusada).</summary>
    public bool Commit(DateTimeOffset now)
    {
        if (Status != ReservationStatus.Active)
        {
            return false;
        }

        Status = ReservationStatus.Committed;
        Close(now);
        return true;
    }

    /// <summary>
    /// Pedido cancelado ou reserva vencida. Devolve as linhas a pôr de volta no disponível; vazio se não havia nada
    /// ativo (já devolvida, efetivada ou recusada). Quem chama devolve o estoque na mesma transação.
    /// </summary>
    public IReadOnlyList<ReservationLine> Release(DateTimeOffset now)
    {
        if (Status != ReservationStatus.Active)
        {
            return [];
        }

        Status = ReservationStatus.Released;
        Close(now);
        return Lines;
    }

    public bool IsExpired(DateTimeOffset now) => Status == ReservationStatus.Active && now >= ExpiresAt;

    private static ReservationId Of(Guid orderId) =>
        orderId == Guid.Empty ? throw new ArgumentException("A reserva precisa do pedido.", nameof(orderId)) : new ReservationId(orderId);

    private void Close(DateTimeOffset now)
    {
        ClosedAt = now;
        Revision++;
    }
}

public static class ReservationErrors
{
    public static readonly Error InvalidReservation =
        Error.Validation("Inventory.InvalidReservation", $"Pedido de reserva sem itens, com quantidade inválida ou com mais de {StockReservation.MaxLines} ofertas.");

    public static readonly Error ListingNotFound =
        Error.NotFound("Inventory.ListingNotFound", "Uma ou mais ofertas do pedido não existem mais.");

    public static readonly Error InsufficientStock =
        Error.Conflict("Inventory.InsufficientStock", "Uma ou mais ofertas do pedido não têm a quantidade disponível.");

    public static readonly Error OrderCancelled =
        Error.Conflict("Inventory.OrderCancelled", "O pedido foi cancelado antes de o estoque ser reservado.");

    public static readonly Error ReservationNotFound =
        Error.NotFound("Inventory.ReservationNotFound", "O pedido foi confirmado sem reserva de estoque.");

    public static readonly Error ReservationRejected =
        Error.Conflict("Inventory.ReservationRejected", "O pedido foi confirmado com a reserva de estoque recusada.");

    public static readonly Error ReservationReleased =
        Error.Conflict("Inventory.ReservationReleased", "A reserva do pedido venceu ou foi devolvida.");

    public static readonly Error PriceChanged =
        Error.Conflict("Inventory.PriceChanged", "O preço de uma ou mais ofertas mudou desde que o carrinho foi fechado.");

    private static readonly Error[] Known =
        [InvalidReservation, ListingNotFound, InsufficientStock, OrderCancelled, ReservationReleased, PriceChanged];

    /// <summary>O erro do código gravado na reserva recusada (para responder igual numa repetição).</summary>
    public static Error Describe(string? code) =>
        Known.FirstOrDefault(error => error.Code == code) ?? InvalidReservation;
}
