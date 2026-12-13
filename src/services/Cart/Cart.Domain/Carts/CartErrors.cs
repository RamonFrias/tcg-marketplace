using BuildingBlocks.SharedKernel;

namespace Cart.Domain.Carts;

public static class CartErrors
{
    public static readonly Error InvalidQuantity =
        Error.Validation("Cart.InvalidQuantity", $"A quantidade precisa ficar entre 1 e {ShoppingCart.MaxQuantityPerItem}.");

    public static readonly Error TooManyItems =
        Error.Validation("Cart.TooManyItems", $"O carrinho aceita até {ShoppingCart.MaxItems} ofertas diferentes.");

    public static readonly Error ItemNotFound =
        Error.NotFound("Cart.ItemNotFound", "Esta oferta não está no carrinho.");

    public static readonly Error UnknownListing =
        Error.NotFound("Cart.UnknownListing", "Oferta não encontrada (ou ainda não chegou ao carrinho; tente de novo em instantes).");

    public static readonly Error Empty =
        Error.Validation("Cart.Empty", "O carrinho está vazio.");

    public static readonly Error CheckoutInProgress =
        Error.Conflict("Cart.CheckoutInProgress", "Há um checkout em andamento; o carrinho só muda quando o pedido for confirmado ou cancelado.");

    public static readonly Error InvalidPaymentMethod =
        Error.Validation("Cart.InvalidPaymentMethod", "Forma de pagamento inválida: use card ou pix.");

    public static readonly Error CardTokenRequired =
        Error.Validation("Cart.CardTokenRequired", "Pagamento com cartão precisa do cardToken.");

    public static readonly Error CardTokenTooLong =
        Error.Validation("Cart.CardTokenTooLong", $"O cardToken aceita até {ShoppingCart.MaxCardTokenLength} caracteres.");

    public static readonly Error IdempotencyKeyTooLong =
        Error.Validation("Cart.IdempotencyKeyTooLong", $"O header Idempotency-Key aceita até {ShoppingCart.MaxIdempotencyKeyLength} caracteres.");

    public static readonly Error ConcurrentChange =
        Error.Conflict("Cart.ConcurrentChange", "O carrinho mudou em outra requisição ao mesmo tempo; leia de novo e repita.");

    public static readonly Error InvalidListing =
        Error.Validation("Cart.InvalidListing", "Oferta recebida sem os dados mínimos (ids, preço positivo, revisão).");

    public static readonly Error UnsupportedCurrency =
        Error.Validation("Cart.UnsupportedCurrency", "O carrinho só trabalha em reais (BRL).");

    public static Error NotEnoughStock(Guid listingId, int available) =>
        Error.Conflict("Cart.NotEnoughStock", $"A oferta {listingId} tem só {available} unidade(s) disponível(is).");

    public static Error ListingUnavailable(Guid listingId) =>
        Error.Conflict("Cart.ListingUnavailable", $"A oferta {listingId} não está mais disponível; remova-a do carrinho.");
}
