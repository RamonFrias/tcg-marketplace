using BuildingBlocks.SharedKernel;
using Cart.Application.Abstractions;
using Cart.Domain.Carts;
using Cart.Domain.Listings;
using Cart.Domain.Shipping;
using NSubstitute;

namespace Cart.Tests.Domain;

public class CartTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    internal static CartListing Listing(Guid? id = null, Guid? shopId = null, decimal price = 10m, int quantity = 5, int revision = 1) =>
        CartListing.Create(id ?? Guid.CreateVersion7(), shopId ?? Guid.CreateVersion7(), Guid.CreateVersion7(), "nm", "pt", false, null, price, "BRL", quantity, revision, Now).Value;

    /// <summary>Nenhuma loja com frete próprio: vale o padrão.</summary>
    internal static ICartShopRateRepository NoRates()
    {
        var rates = Substitute.For<ICartShopRateRepository>();
        rates.FindManyAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, CartShopRate>());
        return rates;
    }

    private static ShoppingCart NewCart() => ShoppingCart.Create(Guid.CreateVersion7(), Now);

    [Fact]
    public void CartListing_Create_NormalizaSiglas()
    {
        var listing = Listing();

        Assert.Equal(("NM", "PT", Money.Brl(10m)), (listing.Condition, listing.Language, listing.Price));
    }

    [Theory]
    [InlineData(0, "BRL", 1, 1)]
    [InlineData(10, "USD", 1, 1)]
    [InlineData(10, "BRL", -1, 1)]
    [InlineData(10, "BRL", 1, 0)]
    public void CartListing_Create_DadosInvalidos_Falha(decimal price, string currency, int quantity, int revision)
    {
        var result = CartListing.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), "NM", "PT", false, null, price, currency, quantity, revision, Now);

        Assert.True(result.IsFailure);
    }

    [Fact]
    public void CartListing_ApplyIfNewer_SoAceitaRevisaoMaior()
    {
        var id = Guid.CreateVersion7();
        var current = Listing(id, price: 10m, revision: 2);

        Assert.False(current.ApplyIfNewer(Listing(id, price: 99m, revision: 2)));
        Assert.False(current.ApplyIfNewer(Listing(id, price: 99m, revision: 1)));
        Assert.True(current.ApplyIfNewer(Listing(id, price: 12m, quantity: 1, revision: 3)));
        Assert.Equal((Money.Brl(12m), 1, 3), (current.Price, current.Quantity, current.Revision));
    }

    [Fact]
    public void SetItem_NovaOfertaEDepoisMesmaOferta_SubstituiAQuantidade()
    {
        var cart = NewCart();
        var listing = Listing();

        Assert.True(cart.SetItem(listing, 2, Now).IsSuccess);
        Assert.True(cart.SetItem(listing, 4, Now).IsSuccess);

        var item = Assert.Single(cart.Items);
        Assert.Equal((listing.ListingId, listing.ShopId, 4), (item.ListingId, item.ShopId, item.Quantity));
        Assert.Equal(2, cart.Revision);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(ShoppingCart.MaxQuantityPerItem + 1)]
    public void SetItem_QuantidadeForaDoLimite_Falha(int quantity)
    {
        Assert.Equal(CartErrors.InvalidQuantity, NewCart().SetItem(Listing(quantity: 500), quantity, Now).Error);
    }

    [Fact]
    public void SetItem_AcimaDoEstoque_Conflito()
    {
        var result = NewCart().SetItem(Listing(quantity: 2), 3, Now);

        Assert.Equal(("Cart.NotEnoughStock", ErrorType.Conflict), (result.Error.Code, result.Error.Type));
    }

    [Fact]
    public void SetItem_MaisOfertasQueOLimite_Falha()
    {
        var cart = NewCart();
        for (var i = 0; i < ShoppingCart.MaxItems; i++)
        {
            Assert.True(cart.SetItem(Listing(), 1, Now).IsSuccess);
        }

        Assert.Equal(CartErrors.TooManyItems, cart.SetItem(Listing(), 1, Now).Error);
    }

    [Fact]
    public void RemoveItem_OfertaForaDoCarrinho_NotFound()
    {
        Assert.Equal(CartErrors.ItemNotFound, NewCart().RemoveItem(Guid.CreateVersion7(), Now).Error);
    }

    [Fact]
    public void StartCheckout_SomaItensEFretePorLoja_ETrava()
    {
        var cart = NewCart();
        var shopA = Guid.CreateVersion7();
        var a1 = Listing(shopId: shopA, price: 10m);
        var a2 = Listing(shopId: shopA, price: 2.5m);
        var b1 = Listing(price: 100m);
        cart.SetItem(a1, 2, Now);
        cart.SetItem(a2, 4, Now);
        cart.SetItem(b1, 1, Now);
        var known = new[] { a1, a2, b1 }.ToDictionary(l => l.ListingId);

        var result = cart.StartCheckout(id => known.GetValueOrDefault(id), _ => Money.Brl(15m), PaymentMethod.Pix, "ignorado", Now);

        Assert.True(result.IsSuccess);
        var checkout = result.Value;
        Assert.Equal(3, checkout.Lines.Count);
        Assert.Equal(2, checkout.Shipping.Count);
        Assert.Equal(Money.Brl(20m + 10m + 100m + 30m), checkout.Total);
        Assert.Null(checkout.CardToken);
        Assert.Equal(checkout.CheckoutId, cart.PendingCheckoutId);
        Assert.True(cart.HasPendingCheckout(Now));
        Assert.Equal(CartErrors.CheckoutInProgress, cart.SetItem(a1, 1, Now.AddMinutes(1)).Error);
        Assert.Equal(CartErrors.CheckoutInProgress, cart.RemoveItem(a1.ListingId, Now.AddMinutes(1)).Error);
        Assert.Equal(CartErrors.CheckoutInProgress, cart.StartCheckout(id => known.GetValueOrDefault(id), _ => Money.Brl(15m), PaymentMethod.Pix, null, Now.AddMinutes(1)).Error);
    }

    [Fact]
    public void StartCheckout_TravaVencida_LiberaOCarrinho()
    {
        var cart = NewCart();
        var listing = Listing();
        cart.SetItem(listing, 1, Now);
        cart.StartCheckout(_ => listing, _ => Money.Brl(15m), PaymentMethod.Pix, null, Now);

        var later = Now + ShoppingCart.PendingCheckoutTimeout;

        Assert.False(cart.HasPendingCheckout(later));
        Assert.True(cart.SetItem(listing, 2, later).IsSuccess);
    }

    [Fact]
    public void StartCheckout_CarrinhoVazio_Falha()
    {
        Assert.Equal(CartErrors.Empty, NewCart().StartCheckout(_ => null, _ => Money.Brl(15m), PaymentMethod.Pix, null, Now).Error);
    }

    [Fact]
    public void StartCheckout_CartaoSemToken_Falha()
    {
        var cart = NewCart();
        var listing = Listing();
        cart.SetItem(listing, 1, Now);

        Assert.Equal(CartErrors.CardTokenRequired, cart.StartCheckout(_ => listing, _ => Money.Brl(15m), PaymentMethod.Card, " ", Now).Error);
        Assert.Null(cart.PendingCheckoutId);
    }

    [Fact]
    public void StartCheckout_CartaoComToken_LevaOToken()
    {
        var cart = NewCart();
        var listing = Listing();
        cart.SetItem(listing, 1, Now);

        var result = cart.StartCheckout(_ => listing, _ => Money.Brl(15m), PaymentMethod.Card, " tok_ok ", Now);

        Assert.Equal("tok_ok", result.Value.CardToken);
    }

    [Fact]
    public void StartCheckout_OfertaSumiuOuSemEstoque_FalhaSemTravar()
    {
        var cart = NewCart();
        var listing = Listing(quantity: 5);
        cart.SetItem(listing, 3, Now);

        Assert.Equal("Cart.ListingUnavailable", cart.StartCheckout(_ => null, _ => Money.Brl(15m), PaymentMethod.Pix, null, Now).Error.Code);
        Assert.Equal("Cart.NotEnoughStock", cart.StartCheckout(_ => Listing(listing.ListingId, quantity: 2, revision: 2), _ => Money.Brl(15m), PaymentMethod.Pix, null, Now).Error.Code);
        Assert.Null(cart.PendingCheckoutId);
    }

    [Theory]
    [InlineData("card", PaymentMethod.Card)]
    [InlineData(" PIX ", PaymentMethod.Pix)]
    public void PaymentMethods_TryParse_AceitaCodigos(string code, PaymentMethod expected)
    {
        Assert.True(PaymentMethods.TryParse(code, out var method));
        Assert.Equal(expected, method);
        Assert.False(PaymentMethods.TryParse("boleto", out _));
    }
}
