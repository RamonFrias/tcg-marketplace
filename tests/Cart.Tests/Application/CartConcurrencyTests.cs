using BuildingBlocks.Application;
using BuildingBlocks.Contracts.Cart;
using Cart.Application.Abstractions;
using Cart.Application.UseCases.Carts;
using Cart.Domain.Carts;
using Cart.Domain.Listings;
using Cart.Tests.Domain;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Cart.Tests.Application;

/// <summary>Colisões no banco (revisão do carrinho ou chave do primeiro item) viram 409, nunca 500.</summary>
public class CartConcurrencyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    private readonly ICartRepository _carts = Substitute.For<ICartRepository>();
    private readonly ICartListingRepository _listings = Substitute.For<ICartListingRepository>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly ICartShopRateRepository _rates = CartTests.NoRates();
    private readonly IIntegrationEventPublisher _publisher = Substitute.For<IIntegrationEventPublisher>();
    private readonly TimeProvider _clock = Substitute.For<TimeProvider>();
    private readonly Guid _customer = Guid.CreateVersion7();
    private readonly CartListing _listing = CartTests.Listing();

    public CartConcurrencyTests()
    {
        _clock.GetUtcNow().Returns(Now);
        _listings.FindAsync(_listing.ListingId, Arg.Any<CancellationToken>()).Returns(_listing);
        _listings.FindManyAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, CartListing> { [_listing.ListingId] = _listing });
    }

    public static TheoryData<string> Exceptions() => ["concorrencia", "duplicada"];

    private void SaveThrows(string kind) =>
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(kind == "concorrencia"
            ? new ConcurrencyConflictException("x", new InvalidOperationException())
            : new DuplicateKeyException("x", new InvalidOperationException()));

    private ShoppingCart CartWithItem()
    {
        var cart = ShoppingCart.Create(_customer, Now);
        cart.SetItem(_listing, 1, Now);
        _carts.FindAsync(_customer, Arg.Any<CancellationToken>()).Returns(cart);
        return cart;
    }

    [Theory]
    [MemberData(nameof(Exceptions))]
    public async Task SetCartItem_ColisaoNoBanco_Conflito(string kind)
    {
        SaveThrows(kind);
        var handler = new SetCartItemHandler(_carts, _listings, _unitOfWork, _clock);

        var result = await handler.Handle(new SetCartItemCommand(_listing.ListingId, 1, _customer), TestContext.Current.CancellationToken);

        Assert.Equal(CartErrors.ConcurrentChange, result.Error);
    }

    [Theory]
    [MemberData(nameof(Exceptions))]
    public async Task RemoveCartItem_ColisaoNoBanco_Conflito(string kind)
    {
        CartWithItem();
        SaveThrows(kind);
        var handler = new RemoveCartItemHandler(_carts, _unitOfWork, _clock);

        var result = await handler.Handle(new RemoveCartItemCommand(_customer, _listing.ListingId), TestContext.Current.CancellationToken);

        Assert.Equal(CartErrors.ConcurrentChange, result.Error);
    }

    [Theory]
    [MemberData(nameof(Exceptions))]
    public async Task Checkout_ColisaoNoBanco_Conflito(string kind)
    {
        CartWithItem();
        SaveThrows(kind);
        var handler = new CheckoutHandler(_carts, _listings, _rates, _publisher, _unitOfWork, _clock);

        var result = await handler.Handle(new CheckoutCommand("pix", null, _customer, "c@tcg.test", "k"), TestContext.Current.CancellationToken);

        Assert.Equal(CartErrors.ConcurrentChange, result.Error);
    }

    [Fact]
    public async Task Checkout_MesmaChaveDepoisDaTravaVencer_AbreOutroCheckout()
    {
        CartWithItem();
        var handler = new CheckoutHandler(_carts, _listings, _rates, _publisher, _unitOfWork, _clock);
        var command = new CheckoutCommand("pix", null, _customer, "c@tcg.test", "k");
        var first = await handler.Handle(command, TestContext.Current.CancellationToken);

        _clock.GetUtcNow().Returns(Now + ShoppingCart.PendingCheckoutTimeout);
        var later = await handler.Handle(command, TestContext.Current.CancellationToken);

        Assert.NotEqual(first.Value.CheckoutId, later.Value.CheckoutId);
        _publisher.Received(2).Publish(Arg.Any<CheckoutRequested>());
    }

    [Fact]
    public async Task GetCart_ComCheckoutPendente_MostraOId()
    {
        var cart = CartWithItem();
        cart.StartCheckout(_ => _listing, _ => ShippingFees.Default, PaymentMethod.Pix, null, Now);
        var handler = new GetCartHandler(_carts, _listings, _rates, _clock);

        var response = (await handler.Handle(new GetCartQuery(_customer), TestContext.Current.CancellationToken)).Value;

        Assert.Equal(cart.PendingCheckoutId, response.PendingCheckoutId);
    }

    [Fact]
    public void SetItem_OfertaMudouDeLoja_AtualizaALojaDoItem()
    {
        var cart = CartWithItem();
        var moved = CartListing.Create(_listing.ListingId, Guid.CreateVersion7(), _listing.CardId, "NM", "PT", false, null, 10m, "BRL", 5, 2, Now).Value;

        cart.SetItem(moved, 2, Now);

        Assert.Equal(moved.ShopId, Assert.Single(cart.Items).ShopId);
    }
}
