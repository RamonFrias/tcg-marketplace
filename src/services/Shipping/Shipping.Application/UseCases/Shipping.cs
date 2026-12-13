using System.Text.Json.Serialization;
using BuildingBlocks.Application;
using BuildingBlocks.Contracts.Shipping;
using BuildingBlocks.SharedKernel;
using Shipping.Domain.Shipping;

namespace Shipping.Application.UseCases;

public interface IShopShippingRepository
{
    Task<ShopShipping?> FindAsync(Guid shopId, CancellationToken cancellationToken);

    void Add(ShopShipping shop);
}

public interface IShipmentRepository
{
    Task<Shipment?> FindAsync(Guid shipmentId, CancellationToken cancellationToken);

    /// <summary>Os envios do pedido, um por loja.</summary>
    Task<IReadOnlyList<Shipment>> ListByOrderAsync(Guid orderId, CancellationToken cancellationToken);

    /// <summary>Os envios da loja, dos mais antigos esperando despacho para os mais novos.</summary>
    Task<IReadOnlyList<Shipment>> ListByShopAsync(Guid shopId, ShipmentStatus? status, int take, CancellationToken cancellationToken);

    void Add(Shipment shipment);
}

/// <summary>Efeito do ShopRegistered do Store: a loja passa a existir no Shipping, com o dono e o frete padrão.</summary>
public sealed record RegisterShopCommand(Guid MessageId, Guid ShopId, Guid? OwnerId) : ICommand;

/// <summary>O lojista define o frete fixo da loja.</summary>
public sealed record SetShippingRateCommand(Guid ShopId, decimal Fee, [property: JsonIgnore] Actor? Actor = null) : ICommand;

/// <summary>Uma loja de um pedido confirmado.</summary>
public sealed record ConfirmedShop(Guid ShopId, int ItemCount, decimal ShippingFee);

/// <summary>Efeito do OrderConfirmed: um envio por loja do pedido.</summary>
public sealed record CreateShipmentsCommand(
    Guid MessageId,
    Guid OrderId,
    Guid CustomerId,
    string CustomerEmail,
    IReadOnlyList<ConfirmedShop> Shops) : ICommand;

/// <summary>O lojista despacha o envio com o código de rastreio.</summary>
public sealed record ShipShipmentCommand(Guid ShipmentId, string TrackingCode, [property: JsonIgnore] Actor? Actor = null) : ICommand;

public sealed class RegisterShopHandler(
    IShopShippingRepository shops,
    IInbox inbox,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<RegisterShopCommand>
{
    public const string Consumer = "shipping.shop-registered";

    public async Task<Result> Handle(RegisterShopCommand command, CancellationToken cancellationToken)
    {
        if (await inbox.HasProcessedAsync(command.MessageId, Consumer, cancellationToken))
        {
            return Result.Success();
        }

        if (command.ShopId == Guid.Empty)
        {
            return Result.Failure(ShippingErrors.UnknownShop);
        }

        var now = clock.GetUtcNow();
        var shop = await shops.FindAsync(command.ShopId, cancellationToken);
        if (shop is null)
        {
            shops.Add(ShopShipping.Register(command.ShopId, command.OwnerId, now));
        }
        else
        {
            shop.UpdateOwner(command.OwnerId, now);
        }

        inbox.MarkProcessed(command.MessageId, Consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public sealed class SetShippingRateHandler(
    IShopShippingRepository shops,
    IIntegrationEventPublisher publisher,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<SetShippingRateCommand>
{
    public async Task<Result> Handle(SetShippingRateCommand command, CancellationToken cancellationToken)
    {
        var shop = await shops.FindAsync(command.ShopId, cancellationToken);
        if (shop is null)
        {
            return Result.Failure(ShippingErrors.UnknownShop);
        }

        if (command.Actor?.CanManage(shop.OwnerId) != true)
        {
            return Result.Failure(ShippingErrors.NotShopOwner);
        }

        var now = clock.GetUtcNow();
        var changed = shop.SetFee(command.Fee, now);
        if (changed.IsFailure || !changed.Value)
        {
            return changed.IsFailure ? Result.Failure(changed.Error) : Result.Success();
        }

        publisher.Publish(new ShippingRateChanged(Guid.CreateVersion7(now), now, shop.ShopId, shop.Fee.Amount, shop.Fee.Currency, shop.Revision));
        return await ShippingSaves.SaveAsync(unitOfWork, cancellationToken);
    }
}

/// <summary>
/// Um envio por loja do pedido confirmado. Idempotente pelo Inbox e pelo índice único (pedido, loja): mensagem repetida
/// não cria outro; duas entregas ao mesmo tempo colidem no banco e a segunda é reentregue.
/// </summary>
public sealed class CreateShipmentsHandler(
    IShipmentRepository shipments,
    IInbox inbox,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<CreateShipmentsCommand>
{
    public const string Consumer = "shipping.order-confirmed";

    public async Task<Result> Handle(CreateShipmentsCommand command, CancellationToken cancellationToken)
    {
        if (await inbox.HasProcessedAsync(command.MessageId, Consumer, cancellationToken))
        {
            return Result.Success();
        }

        var now = clock.GetUtcNow();
        var existing = (await shipments.ListByOrderAsync(command.OrderId, cancellationToken)).Select(s => s.ShopId).ToHashSet();
        var created = new List<Shipment>();
        foreach (var shop in command.Shops ?? [])
        {
            if (existing.Contains(shop.ShopId))
            {
                continue;
            }

            if (created.Exists(s => s.ShopId == shop.ShopId))
            {
                // A mesma loja duas vezes no pedido: contrato quebrado, como abaixo.
                return Result.Failure(ShippingErrors.InvalidShipment);
            }

            var shipment = Shipment.Create(command.OrderId, shop.ShopId, command.CustomerId, command.CustomerEmail, shop.ItemCount, shop.ShippingFee, now);
            if (shipment.IsFailure)
            {
                // Contrato quebrado: vai para a dead-letter sem criar nenhum envio do pedido.
                return Result.Failure(shipment.Error);
            }

            created.Add(shipment.Value);
        }

        created.ForEach(shipments.Add);
        inbox.MarkProcessed(command.MessageId, Consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public sealed class ShipShipmentHandler(
    IShipmentRepository shipments,
    IShopShippingRepository shops,
    IIntegrationEventPublisher publisher,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<ShipShipmentCommand>
{
    public async Task<Result> Handle(ShipShipmentCommand command, CancellationToken cancellationToken)
    {
        var shipment = await shipments.FindAsync(command.ShipmentId, cancellationToken);
        if (shipment is null)
        {
            return Result.Failure(ShippingErrors.ShipmentNotFound);
        }

        // Envio de outra loja responde como inexistente, para não revelar que o id existe (como os envios do pedido).
        var shop = await shops.FindAsync(shipment.ShopId, cancellationToken);
        if (command.Actor?.CanManage(shop?.OwnerId) != true)
        {
            return Result.Failure(ShippingErrors.ShipmentNotFound);
        }

        var now = clock.GetUtcNow();
        var shipped = shipment.Ship(command.TrackingCode, now);
        if (shipped.IsFailure)
        {
            return shipped;
        }

        publisher.Publish(new ShipmentShipped(
            Guid.CreateVersion7(now),
            now,
            shipment.Id.Value,
            shipment.OrderId,
            shipment.ShopId,
            shipment.CustomerId,
            shipment.CustomerEmail,
            shipment.TrackingCode!));
        return await ShippingSaves.SaveAsync(unitOfWork, cancellationToken);
    }
}

internal static class ShippingSaves
{
    public static async Task<Result> SaveAsync(IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (ConcurrencyConflictException)
        {
            // Outra requisição mudou o mesmo registro: nada foi gravado nem publicado; quem chamou lê de novo e repete.
            return Result.Failure(ShippingErrors.ConcurrentChange);
        }
    }
}

public sealed record ShippingRateResponse(Guid ShopId, decimal Fee, string Currency);

public sealed record ShipmentResponse(
    Guid Id,
    Guid OrderId,
    Guid ShopId,
    int ItemCount,
    decimal Fee,
    string Status,
    string? TrackingCode,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ShippedAt)
{
    public static ShipmentResponse From(Shipment shipment)
    {
        ArgumentNullException.ThrowIfNull(shipment);
        return new ShipmentResponse(
            shipment.Id.Value,
            shipment.OrderId,
            shipment.ShopId,
            shipment.ItemCount,
            shipment.Fee.Amount,
            shipment.Status == ShipmentStatus.Shipped ? "shipped" : "awaiting_shipment",
            shipment.TrackingCode,
            shipment.CreatedAt,
            shipment.ShippedAt);
    }
}

/// <summary>Frete da loja (leitura aberta, como o catálogo).</summary>
public sealed record GetShippingRateQuery(Guid ShopId) : IQuery<ShippingRateResponse>;

/// <summary>Envios de um pedido: só o cliente dele ou um admin.</summary>
public sealed record ListOrderShipmentsQuery(Guid OrderId, Actor Actor) : IQuery<IReadOnlyList<ShipmentResponse>>;

/// <summary>Envios de uma loja: só o dono ou um admin. Sem status, traz todos.</summary>
public sealed record ListShopShipmentsQuery(Guid ShopId, Actor Actor, string? Status = null) : IQuery<IReadOnlyList<ShipmentResponse>>;

public sealed class GetShippingRateHandler(IShopShippingRepository shops) : IQueryHandler<GetShippingRateQuery, ShippingRateResponse>
{
    public async Task<Result<ShippingRateResponse>> Handle(GetShippingRateQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var shop = await shops.FindAsync(query.ShopId, cancellationToken);
        return shop is null ? ShippingErrors.UnknownShop : new ShippingRateResponse(shop.ShopId, shop.Fee.Amount, shop.Fee.Currency);
    }
}

public sealed class ListOrderShipmentsHandler(IShipmentRepository shipments)
    : IQueryHandler<ListOrderShipmentsQuery, IReadOnlyList<ShipmentResponse>>
{
    public async Task<Result<IReadOnlyList<ShipmentResponse>>> Handle(ListOrderShipmentsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var found = await shipments.ListByOrderAsync(query.OrderId, cancellationToken);

        // Todos os envios do pedido são do mesmo cliente. Para quem não é o dono, o pedido "não tem envios" (sem revelar que existe).
        var visible = found.Where(s => query.Actor.CanManage(s.CustomerId)).Select(ShipmentResponse.From).ToList();
        return Result.Success<IReadOnlyList<ShipmentResponse>>(visible);
    }
}

public sealed class ListShopShipmentsHandler(IShipmentRepository shipments, IShopShippingRepository shops)
    : IQueryHandler<ListShopShipmentsQuery, IReadOnlyList<ShipmentResponse>>
{
    public const int Take = 100;

    public async Task<Result<IReadOnlyList<ShipmentResponse>>> Handle(ListShopShipmentsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var shop = await shops.FindAsync(query.ShopId, cancellationToken);
        if (shop is null)
        {
            return ShippingErrors.UnknownShop;
        }

        if (!query.Actor.CanManage(shop.OwnerId))
        {
            return ShippingErrors.NotShopOwner;
        }

        ShipmentStatus? status = query.Status?.Trim().ToLowerInvariant() switch
        {
            null or "" => null,
            "awaiting_shipment" => ShipmentStatus.AwaitingShipment,
            "shipped" => ShipmentStatus.Shipped,
            _ => (ShipmentStatus)0,
        };
        if (status == 0)
        {
            return Error.Validation("Shipping.InvalidStatus", "Status do envio: awaiting_shipment ou shipped.");
        }

        var found = await shipments.ListByShopAsync(query.ShopId, status, Take, cancellationToken);
        return Result.Success<IReadOnlyList<ShipmentResponse>>([.. found.Select(ShipmentResponse.From)]);
    }
}
