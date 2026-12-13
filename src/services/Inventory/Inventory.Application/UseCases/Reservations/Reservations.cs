using BuildingBlocks.Application;
using BuildingBlocks.Contracts;
using BuildingBlocks.Contracts.Inventory;
using BuildingBlocks.SharedKernel;
using Inventory.Application.Abstractions;
using Inventory.Application.IntegrationEvents;
using Inventory.Domain.Listings;
using Inventory.Domain.Reservations;

namespace Inventory.Application.UseCases.Reservations;

/// <summary>Efeito do StockReservationRequested do Ordering: reservar o estoque do pedido, tudo ou nada.</summary>
public sealed record ReserveStockCommand(Guid MessageId, Guid OrderId, IReadOnlyList<ReserveStockItem> Items) : ICommand;

public sealed record ReserveStockItem(Guid ListingId, int Quantity, decimal UnitPrice);

/// <summary>Efeito do OrderConfirmed: a saída do estoque reservado fica definitiva.</summary>
public sealed record CommitReservationCommand(Guid MessageId, Guid OrderId) : ICommand;

/// <summary>Efeito do OrderCancelled: o estoque reservado volta ao disponível.</summary>
public sealed record ReleaseReservationCommand(Guid MessageId, Guid OrderId) : ICommand;

/// <summary>Disparado pelo timer: devolve as reservas ativas que passaram do prazo (20 min).</summary>
public sealed record ExpireReservationsCommand : ICommand;

/// <summary>
/// Reserva do checkout (ADR 0016). Tudo ou nada: confere existência, preço e disponível de todas as ofertas antes de
/// tirar qualquer unidade. A resposta (StockReserved ou StockReservationRejected), as ofertas alteradas, a reserva e a
/// marca do Inbox vão no mesmo SaveChanges.
/// </summary>
/// <remarks>
/// Colisões no banco (o lojista mudou a oferta ao mesmo tempo, ou duas entregas da mesma mensagem) sobem como exceção:
/// nada foi gravado, a mensagem volta para a fila e a reentrega relê o estado. Um pedido que já tem reserva recebe de
/// novo a resposta gravada, sem reservar outra vez.
/// </remarks>
public sealed class ReserveStockHandler(
    IStockReservationRepository reservations,
    IListingRepository listings,
    IInbox inbox,
    IIntegrationEventPublisher publisher,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<ReserveStockCommand>
{
    public const string Consumer = "inventory.stock-reservation-requested";

    public async Task<Result> Handle(ReserveStockCommand command, CancellationToken cancellationToken)
    {
        if (await inbox.HasProcessedAsync(command.MessageId, Consumer, cancellationToken))
        {
            return Result.Success();
        }

        if (command.OrderId == Guid.Empty)
        {
            // Sem o pedido não há a quem responder: vai para a dead-letter.
            return Result.Failure(Error.Validation("Inventory.OrderRequired", "StockReservationRequested sem o id do pedido."));
        }

        var now = clock.GetUtcNow();
        var reservation = await reservations.FindAsync(command.OrderId, cancellationToken);
        IReadOnlyList<Guid> culprits = [];
        if (reservation is null)
        {
            (reservation, culprits) = await TryReserveAsync(command, now, cancellationToken);
            reservations.Add(reservation);
        }

        publisher.Publish(ReservationIntegrationEvents.Outcome(reservation, now, culprits));
        inbox.MarkProcessed(command.MessageId, Consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    private async Task<(StockReservation Reservation, IReadOnlyList<Guid> Culprits)> TryReserveAsync(
        ReserveStockCommand command,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var items = command.Items ?? [];
        var invalid = items.Count == 0
            || items.Count > StockReservation.MaxLines
            || items.Any(item => item.ListingId == Guid.Empty || item.Quantity < 1 || item.Quantity > Listing.MaxQuantity)
            || items.Select(item => item.ListingId).Distinct().Count() != items.Count;
        if (invalid)
        {
            return (StockReservation.Reject(command.OrderId, ReservationErrors.InvalidReservation, now), []);
        }

        var found = await listings.GetManyAsync([.. items.Select(item => item.ListingId)], cancellationToken);
        var rejection = Check(items, found);
        if (rejection is not null)
        {
            return (StockReservation.Reject(command.OrderId, rejection.Value.Error, now), rejection.Value.Culprits);
        }

        foreach (var item in items)
        {
            var listing = found[item.ListingId];
            var reserved = listing.Reserve(item.Quantity, now);
            if (reserved.IsFailure)
            {
                // Check já garantiu o disponível; chegar aqui é bug, e a exceção desfaz tudo (nada foi gravado).
                throw new InvalidOperationException($"Reserva da oferta {item.ListingId} falhou depois da conferência: {reserved.Error.Code}.");
            }

            // Cart e Search atualizam o disponível pela revisão nova.
            publisher.Publish(ListingIntegrationEvents.Updated(listing, now));
        }

        return (StockReservation.Reserve(command.OrderId, items.Select(item => (item.ListingId, item.Quantity)), now), []);
    }

    /// <summary>A primeira regra que falha, com as ofertas que a quebraram; nulo se dá para reservar tudo.</summary>
    private static (Error Error, IReadOnlyList<Guid> Culprits)? Check(
        IReadOnlyList<ReserveStockItem> items,
        IReadOnlyDictionary<Guid, Listing> found)
    {
        var missing = items.Where(item => !found.ContainsKey(item.ListingId)).Select(item => item.ListingId).ToList();
        if (missing.Count > 0)
        {
            return (ReservationErrors.ListingNotFound, missing);
        }

        var repriced = items
            .Where(item => found[item.ListingId].Price.Amount != item.UnitPrice || found[item.ListingId].Price.Currency != Money.Brazil)
            .Select(item => item.ListingId)
            .ToList();
        if (repriced.Count > 0)
        {
            return (ReservationErrors.PriceChanged, repriced);
        }

        var lacking = items.Where(item => item.Quantity > found[item.ListingId].Quantity).Select(item => item.ListingId).ToList();
        return lacking.Count > 0 ? (ReservationErrors.InsufficientStock, lacking) : null;
    }
}

public sealed class CommitReservationHandler(
    IStockReservationRepository reservations,
    IInbox inbox,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<CommitReservationCommand>
{
    public const string Consumer = "inventory.order-confirmed";

    public async Task<Result> Handle(CommitReservationCommand command, CancellationToken cancellationToken)
    {
        if (await inbox.HasProcessedAsync(command.MessageId, Consumer, cancellationToken))
        {
            return Result.Success();
        }

        // Confirmar sem reserva ativa não deveria acontecer (a saga só confirma depois de StockReserved e antes do
        // vencimento). Se acontecer, o estoque pode ter ido para outro cliente: a dead-letter deixa o caso visível.
        var reservation = await reservations.FindAsync(command.OrderId, cancellationToken);
        if (reservation is null)
        {
            return Result.Failure(ReservationErrors.ReservationNotFound);
        }

        if (!reservation.Commit(clock.GetUtcNow()) && reservation.Status != ReservationStatus.Committed)
        {
            return Result.Failure(reservation.Status == ReservationStatus.Rejected
                ? ReservationErrors.ReservationRejected
                : ReservationErrors.ReservationReleased);
        }

        inbox.MarkProcessed(command.MessageId, Consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public sealed class ReleaseReservationHandler(
    IStockReservationRepository reservations,
    IListingRepository listings,
    IInbox inbox,
    IIntegrationEventPublisher publisher,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<ReleaseReservationCommand>
{
    public const string Consumer = "inventory.order-cancelled";

    public async Task<Result> Handle(ReleaseReservationCommand command, CancellationToken cancellationToken)
    {
        if (await inbox.HasProcessedAsync(command.MessageId, Consumer, cancellationToken))
        {
            return Result.Success();
        }

        var now = clock.GetUtcNow();
        var reservation = await reservations.FindAsync(command.OrderId, cancellationToken);
        if (reservation is null)
        {
            // O cancelamento chegou antes do pedido de reserva (a saga desistiu por timeout). Fica registrado como
            // recusado, para o pedido de reserva atrasado não tirar estoque de um pedido que já morreu.
            reservations.Add(StockReservation.Reject(command.OrderId, ReservationErrors.OrderCancelled, now));
        }
        else
        {
            await ReservationRelease.ReturnStockAsync(reservation.Release(now), listings, publisher, now, cancellationToken);
        }

        inbox.MarkProcessed(command.MessageId, Consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public sealed class ExpireReservationsHandler(
    IStockReservationRepository reservations,
    IListingRepository listings,
    IIntegrationEventPublisher publisher,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<ExpireReservationsCommand>
{
    /// <summary>Reservas por execução do timer; o resto fica para a próxima.</summary>
    public const int BatchSize = 50;

    public async Task<Result> Handle(ExpireReservationsCommand command, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var expired = await reservations.FindExpiredAsync(now, BatchSize, cancellationToken);
        if (expired.Count == 0)
        {
            return Result.Success();
        }

        foreach (var reservation in expired)
        {
            await ReservationRelease.ReturnStockAsync(reservation.Release(now), listings, publisher, now, cancellationToken);
        }

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConcurrencyConflictException)
        {
            // O cancelamento de um pedido ou o lojista mexeu ao mesmo tempo: nada foi gravado; o próximo disparo relê.
            return Result.Failure(ListingErrors.ConcurrencyConflict);
        }

        return Result.Success();
    }
}

internal static class ReservationRelease
{
    /// <summary>Põe de volta no disponível o que a reserva tinha tirado e avisa Cart e Search pela revisão nova.</summary>
    public static async Task ReturnStockAsync(
        IReadOnlyList<ReservationLine> lines,
        IListingRepository listings,
        IIntegrationEventPublisher publisher,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (lines.Count == 0)
        {
            return;
        }

        var found = await listings.GetManyAsync([.. lines.Select(line => line.ListingId)], cancellationToken);
        foreach (var line in lines)
        {
            if (found.TryGetValue(line.ListingId, out var listing))
            {
                listing.Release(line.Quantity, now);
                publisher.Publish(ListingIntegrationEvents.Updated(listing, now));
            }
        }
    }
}

/// <summary>Traduz o estado da reserva para a resposta à saga.</summary>
public static class ReservationIntegrationEvents
{
    public static IIntegrationEvent Outcome(StockReservation reservation, DateTimeOffset now, IReadOnlyList<Guid>? culprits = null)
    {
        ArgumentNullException.ThrowIfNull(reservation);
        var eventId = Guid.CreateVersion7(now);

        // Ativa mas vencida (o timer ainda não passou): responder "reservado" com prazo no passado enganaria a saga.
        var alive = reservation.Status == ReservationStatus.Committed
            || (reservation.Status == ReservationStatus.Active && !reservation.IsExpired(now));
        if (alive)
        {
            return new StockReserved(eventId, now, reservation.OrderId, reservation.ExpiresAt);
        }

        var error = reservation.Status == ReservationStatus.Rejected
            ? ReservationErrors.Describe(reservation.RejectionReason)
            : ReservationErrors.ReservationReleased;
        return new StockReservationRejected(eventId, now, reservation.OrderId, error.Code, error.Message, culprits ?? []);
    }
}
