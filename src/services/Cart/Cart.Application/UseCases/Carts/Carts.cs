using System.Text.Json.Serialization;
using BuildingBlocks.Application;
using BuildingBlocks.SharedKernel;
using Cart.Application.Abstractions;
using Cart.Application.IntegrationEvents;
using Cart.Application.UseCases.Shipping;
using Cart.Domain.Carts;
using Cart.Domain.Listings;
using FluentValidation;

namespace Cart.Application.UseCases.Carts;

/// <summary>Uma linha do carrinho com o preço e o estoque atuais da oferta.</summary>
/// <param name="Available">Falso se a oferta sumiu ou não tem mais a quantidade pedida.</param>
public sealed record CartItemResponse(
    Guid ListingId,
    Guid ShopId,
    Guid? CardId,
    string? Condition,
    string? Language,
    bool? IsFoil,
    int Quantity,
    decimal? UnitPrice,
    decimal? Total,
    int? InStock,
    bool Available);

/// <summary>Subtotal de uma loja (um subpedido no checkout).</summary>
public sealed record CartShopResponse(Guid ShopId, decimal Items, decimal Shipping, decimal Total);

public sealed record CartResponse(
    IReadOnlyList<CartItemResponse> Items,
    IReadOnlyList<CartShopResponse> Shops,
    decimal Total,
    string Currency,
    Guid? PendingCheckoutId);

/// <summary>O carrinho do cliente logado. Cliente sem carrinho recebe um carrinho vazio.</summary>
public sealed record GetCartQuery(Guid CustomerId) : IQuery<CartResponse>;

public sealed class GetCartHandler(
    ICartRepository carts,
    ICartListingRepository listings,
    ICartShopRateRepository rates,
    TimeProvider clock) : IQueryHandler<GetCartQuery, CartResponse>
{
    public async Task<Result<CartResponse>> Handle(GetCartQuery query, CancellationToken cancellationToken)
    {
        var cart = await carts.FindAsync(query.CustomerId, cancellationToken);
        if (cart is null || cart.Items.Count == 0)
        {
            return new CartResponse([], [], 0m, Money.Brazil, cart?.HasPendingCheckout(clock.GetUtcNow()) == true ? cart.PendingCheckoutId : null);
        }

        var known = await listings.FindManyAsync([.. cart.Items.Select(item => item.ListingId)], cancellationToken);
        var items = cart.Items.Select(item => ToResponse(item, known.GetValueOrDefault(item.ListingId))).ToList();
        var fees = await ShopFees.LoadAsync(rates, items.Where(item => item.Available).Select(item => item.ShopId), cancellationToken);
        var shops = items
            .Where(item => item.Available)
            .GroupBy(item => item.ShopId)
            .Select(group =>
            {
                var subtotal = group.Sum(item => item.Total ?? 0m);
                var shipping = fees(group.Key).Amount;
                return new CartShopResponse(group.Key, subtotal, shipping, subtotal + shipping);
            })
            .ToList();

        return new CartResponse(
            items,
            shops,
            shops.Sum(shop => shop.Total),
            Money.Brazil,
            cart.HasPendingCheckout(clock.GetUtcNow()) ? cart.PendingCheckoutId : null);
    }

    private static CartItemResponse ToResponse(CartItem item, CartListing? listing) =>
        listing is null
            ? new CartItemResponse(item.ListingId, item.ShopId, null, null, null, null, item.Quantity, null, null, null, Available: false)
            : new CartItemResponse(
                item.ListingId,
                listing.ShopId,
                listing.CardId,
                listing.Condition,
                listing.Language,
                listing.IsFoil,
                item.Quantity,
                listing.Price.Amount,
                listing.Price.Multiply(item.Quantity).Amount,
                listing.Quantity,
                Available: listing.Quantity >= item.Quantity);
}

/// <summary>Põe a oferta no carrinho com a quantidade pedida (substitui a anterior). O cliente vem do token.</summary>
public sealed record SetCartItemCommand(Guid ListingId, int Quantity, [property: JsonIgnore] Guid CustomerId = default) : ICommand;

public sealed class SetCartItemValidator : AbstractValidator<SetCartItemCommand>
{
    public SetCartItemValidator()
    {
        RuleFor(c => c.ListingId).NotEmpty();
        RuleFor(c => c.Quantity).InclusiveBetween(1, ShoppingCart.MaxQuantityPerItem).WithMessage(CartErrors.InvalidQuantity.Message);
    }
}

public sealed class SetCartItemHandler(
    ICartRepository carts,
    ICartListingRepository listings,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<SetCartItemCommand>
{
    public async Task<Result> Handle(SetCartItemCommand command, CancellationToken cancellationToken)
    {
        var listing = await listings.FindAsync(command.ListingId, cancellationToken);
        if (listing is null)
        {
            return Result.Failure(CartErrors.UnknownListing);
        }

        var now = clock.GetUtcNow();
        var cart = await carts.FindAsync(command.CustomerId, cancellationToken);
        if (cart is null)
        {
            cart = ShoppingCart.Create(command.CustomerId, now);
            carts.Add(cart);
        }

        var result = cart.SetItem(listing, command.Quantity, now);
        if (result.IsFailure)
        {
            return result;
        }

        return await CartSaves.SaveAsync(unitOfWork, cancellationToken);
    }
}

/// <summary>Tira a oferta do carrinho.</summary>
public sealed record RemoveCartItemCommand(Guid CustomerId, Guid ListingId) : ICommand;

public sealed class RemoveCartItemHandler(
    ICartRepository carts,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<RemoveCartItemCommand>
{
    public async Task<Result> Handle(RemoveCartItemCommand command, CancellationToken cancellationToken)
    {
        var cart = await carts.FindAsync(command.CustomerId, cancellationToken);
        if (cart is null)
        {
            return Result.Failure(CartErrors.ItemNotFound);
        }

        var result = cart.RemoveItem(command.ListingId, clock.GetUtcNow());
        if (result.IsFailure)
        {
            return result;
        }

        return await CartSaves.SaveAsync(unitOfWork, cancellationToken);
    }
}

public sealed record CheckoutResponse(Guid CheckoutId, decimal Total, string Currency);

/// <summary>
/// Gravação do carrinho com concorrência otimista (a revisão do carrinho é o token). Duas requisições do mesmo cliente ao
/// mesmo tempo, ou o primeiro item de um carrinho que ainda não existe enviado duas vezes, colidem no banco: a segunda
/// recebe 409 e repete.
/// </summary>
internal static class CartSaves
{
    public static async Task<Result> SaveAsync(IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (Exception ex) when (ex is ConcurrencyConflictException or DuplicateKeyException)
        {
            return Result.Failure(CartErrors.ConcurrentChange);
        }
    }
}

/// <summary>
/// Fecha o carrinho e publica CheckoutRequested (Outbox, no mesmo SaveChanges da trava do carrinho). O id devolvido é o
/// id do pedido no Ordering. Cliente e e-mail vêm do token. Com o header Idempotency-Key, repetir o mesmo pedido enquanto
/// o checkout está em andamento devolve o mesmo checkout em vez de 409.
/// </summary>
public sealed record CheckoutCommand(
    string PaymentMethod,
    string? CardToken,
    [property: JsonIgnore] Guid CustomerId = default,
    [property: JsonIgnore] string CustomerEmail = "",
    [property: JsonIgnore] string? IdempotencyKey = null) : ICommand<CheckoutResponse>;

public sealed class CheckoutValidator : AbstractValidator<CheckoutCommand>
{
    public CheckoutValidator()
    {
        RuleFor(c => c.PaymentMethod)
            .Must(method => PaymentMethods.TryParse(method, out _))
            .WithMessage(CartErrors.InvalidPaymentMethod.Message);
        RuleFor(c => c.CardToken).MaximumLength(ShoppingCart.MaxCardTokenLength);
        RuleFor(c => c.IdempotencyKey).MaximumLength(ShoppingCart.MaxIdempotencyKeyLength).WithMessage(CartErrors.IdempotencyKeyTooLong.Message);
    }
}

public sealed class CheckoutHandler(
    ICartRepository carts,
    ICartListingRepository listings,
    ICartShopRateRepository rates,
    IIntegrationEventPublisher publisher,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<CheckoutCommand, CheckoutResponse>
{
    public async Task<Result<CheckoutResponse>> Handle(CheckoutCommand command, CancellationToken cancellationToken)
    {
        if (!PaymentMethods.TryParse(command.PaymentMethod, out var method))
        {
            return CartErrors.InvalidPaymentMethod;
        }

        var cart = await carts.FindAsync(command.CustomerId, cancellationToken);
        if (cart is null)
        {
            return CartErrors.Empty;
        }

        var now = clock.GetUtcNow();
        if (cart.IsPendingCheckout(command.IdempotencyKey, now))
        {
            return new CheckoutResponse(cart.PendingCheckoutId!.Value, cart.PendingCheckoutTotal ?? 0m, Money.Brazil);
        }

        var known = await listings.FindManyAsync([.. cart.Items.Select(item => item.ListingId)], cancellationToken);
        var fees = await ShopFees.LoadAsync(rates, known.Values.Select(listing => listing.ShopId), cancellationToken);
        var checkout = cart.StartCheckout(
            listingId => known.GetValueOrDefault(listingId),
            fees,
            method,
            command.CardToken,
            now,
            command.IdempotencyKey);
        if (checkout.IsFailure)
        {
            return checkout.Error;
        }

        publisher.Publish(CartIntegrationEvents.CheckoutRequested(checkout.Value, command.CustomerId, command.CustomerEmail, now));
        var saved = await CartSaves.SaveAsync(unitOfWork, cancellationToken);
        if (saved.IsFailure)
        {
            // Outra requisição mudou o carrinho (ex.: o mesmo checkout repetido ao mesmo tempo): nada foi gravado nem
            // publicado. Repetir com a mesma Idempotency-Key devolve o checkout que venceu.
            return saved.Error;
        }

        return new CheckoutResponse(checkout.Value.CheckoutId, checkout.Value.Total.Amount, checkout.Value.Total.Currency);
    }
}
