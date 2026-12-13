using System.Text.Json;
using BuildingBlocks.Application;
using BuildingBlocks.Contracts;
using BuildingBlocks.Contracts.Cart;
using Cart.Application.Abstractions;
using Cart.Application.UseCases.Carts;
using Cart.Application.UseCases.Listings;
using Cart.Domain.Carts;
using Cart.Domain.Listings;
using Cart.Domain.Shipping;
using Cart.Tests.Domain;
using NSubstitute;

namespace Cart.Tests.Application;

public class CartHandlersTests
{
    private readonly ICartRepository _carts = Substitute.For<ICartRepository>();
    private readonly InMemoryListings _listings = new();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly ICartShopRateRepository _rates = CartTests.NoRates();
    private readonly IIntegrationEventPublisher _publisher = Substitute.For<IIntegrationEventPublisher>();
    private readonly TimeProvider _clock = Substitute.For<TimeProvider>();
    private readonly Guid _customer = Guid.CreateVersion7();

    public CartHandlersTests()
    {
        _clock.GetUtcNow().Returns(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
    }

    private static ApplyListingUpdateCommand Update(Guid id, int revision, decimal price = 10m, int quantity = 5) =>
        new(id, Guid.CreateVersion7(), Guid.CreateVersion7(), "NM", "PT", false, null, price, "BRL", quantity, revision);

    [Fact]
    public async Task ApplyListingUpdate_Nova_GuardaEsalva()
    {
        var handler = new ApplyListingUpdateHandler(_listings, _unitOfWork, _clock);
        var id = Guid.CreateVersion7();

        var result = await handler.Handle(Update(id, 1), TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.NotNull(_listings.Items.GetValueOrDefault(id));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ApplyListingUpdate_RevisaoVelha_NaoSalva()
    {
        var handler = new ApplyListingUpdateHandler(_listings, _unitOfWork, _clock);
        var id = Guid.CreateVersion7();
        await handler.Handle(Update(id, 3, price: 30m), TestContext.Current.CancellationToken);
        _unitOfWork.ClearReceivedCalls();

        var result = await handler.Handle(Update(id, 2, price: 20m), TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(30m, _listings.Items[id].Price.Amount);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ApplyListingUpdate_MoedaEstrangeira_Falha()
    {
        var handler = new ApplyListingUpdateHandler(_listings, _unitOfWork, _clock);

        var result = await handler.Handle(Update(Guid.CreateVersion7(), 1) with { Currency = "USD" }, TestContext.Current.CancellationToken);

        Assert.Equal(CartErrors.UnsupportedCurrency, result.Error);
    }

    [Fact]
    public async Task SetCartItem_OfertaDesconhecida_NotFound()
    {
        var handler = new SetCartItemHandler(_carts, _listings, _unitOfWork, _clock);

        var result = await handler.Handle(new SetCartItemCommand(Guid.CreateVersion7(), 1, _customer), TestContext.Current.CancellationToken);

        Assert.Equal(CartErrors.UnknownListing, result.Error);
    }

    [Fact]
    public async Task SetCartItem_SemCarrinho_CriaOCarrinhoDoCliente()
    {
        var listing = _listings.With(CartTests.Listing());
        var handler = new SetCartItemHandler(_carts, _listings, _unitOfWork, _clock);

        var result = await handler.Handle(new SetCartItemCommand(listing.ListingId, 2, _customer), TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        _carts.Received(1).Add(Arg.Is<ShoppingCart>(c => c.Id.Value == _customer && c.Items.Count == 1));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RemoveCartItem_SemCarrinho_NotFound()
    {
        var handler = new RemoveCartItemHandler(_carts, _unitOfWork, _clock);

        var result = await handler.Handle(new RemoveCartItemCommand(_customer, Guid.CreateVersion7()), TestContext.Current.CancellationToken);

        Assert.Equal(CartErrors.ItemNotFound, result.Error);
    }

    [Fact]
    public async Task GetCart_SemCarrinho_DevolveVazio()
    {
        var handler = new GetCartHandler(_carts, _listings, _rates, _clock);

        var result = await handler.Handle(new GetCartQuery(_customer), TestContext.Current.CancellationToken);

        Assert.Empty(result.Value.Items);
        Assert.Equal(0m, result.Value.Total);
    }

    [Fact]
    public async Task GetCart_ComItens_MostraPrecoAtualFreteEIndisponivel()
    {
        var shop = Guid.CreateVersion7();
        var available = _listings.With(CartTests.Listing(shopId: shop, price: 10m, quantity: 5));
        var gone = CartTests.Listing(shopId: shop);
        var cart = ShoppingCart.Create(_customer, _clock.GetUtcNow());
        cart.SetItem(available, 3, _clock.GetUtcNow());
        cart.SetItem(gone, 1, _clock.GetUtcNow());
        _carts.FindAsync(_customer, Arg.Any<CancellationToken>()).Returns(cart);
        var handler = new GetCartHandler(_carts, _listings, _rates, _clock);

        var response = (await handler.Handle(new GetCartQuery(_customer), TestContext.Current.CancellationToken)).Value;

        Assert.Equal(2, response.Items.Count);
        Assert.False(response.Items.Single(i => i.ListingId == gone.ListingId).Available);
        var shopLine = Assert.Single(response.Shops);
        Assert.Equal((30m, ShippingFees.Default.Amount), (shopLine.Items, shopLine.Shipping));
        Assert.Equal(30m + ShippingFees.Default.Amount, response.Total);
    }

    [Fact]
    public async Task Checkout_PublicaCheckoutRequestedETrava()
    {
        var listing = _listings.With(CartTests.Listing(price: 10m));
        var cart = ShoppingCart.Create(_customer, _clock.GetUtcNow());
        cart.SetItem(listing, 2, _clock.GetUtcNow());
        _carts.FindAsync(_customer, Arg.Any<CancellationToken>()).Returns(cart);
        var handler = new CheckoutHandler(_carts, _listings, _rates, _publisher, _unitOfWork, _clock);

        var result = await handler.Handle(new CheckoutCommand("card", "tok_ok", _customer, "c@tcg.test"), TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(20m + ShippingFees.Default.Amount, result.Value.Total);
        _publisher.Received(1).Publish(Arg.Is<CheckoutRequested>(e =>
            e.CheckoutId == result.Value.CheckoutId
            && e.CustomerId == _customer
            && e.CustomerEmail == "c@tcg.test"
            && e.PaymentMethod == "card"
            && e.CardToken == "tok_ok"
            && e.Items.Count == 1 && e.Items[0].Quantity == 2 && e.Items[0].UnitPrice == 10m
            && e.Shipping.Count == 1
            && e.Total == result.Value.Total));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        Assert.Equal(result.Value.CheckoutId, cart.PendingCheckoutId);
    }

    private void ShopRates(params (Guid Shop, decimal Fee)[] rates)
    {
        var now = _clock.GetUtcNow();
        var copies = rates.ToDictionary(r => r.Shop, r => CartShopRate.Create(r.Shop, r.Fee, "BRL", 1, now).Value);
        _rates.FindManyAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns(copies);
    }

    private ShoppingCart CartWithTwoShops(Guid free, Guid custom)
    {
        var cart = ShoppingCart.Create(_customer, _clock.GetUtcNow());
        cart.SetItem(_listings.With(CartTests.Listing(shopId: free, price: 10m)), 1, _clock.GetUtcNow());
        cart.SetItem(_listings.With(CartTests.Listing(shopId: custom, price: 20m)), 1, _clock.GetUtcNow());
        _carts.FindAsync(_customer, Arg.Any<CancellationToken>()).Returns(cart);
        return cart;
    }

    [Fact]
    public async Task GetCart_LojaComFreteProprio_UsaACopia()
    {
        var (free, custom) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        CartWithTwoShops(free, custom);
        ShopRates((free, 0m), (custom, 9.9m));

        var response = (await new GetCartHandler(_carts, _listings, _rates, _clock).Handle(new GetCartQuery(_customer), TestContext.Current.CancellationToken)).Value;

        Assert.Equal(0m, response.Shops.Single(s => s.ShopId == free).Shipping);
        Assert.Equal(9.9m, response.Shops.Single(s => s.ShopId == custom).Shipping);
        Assert.Equal(39.9m, response.Total);
    }

    [Fact]
    public async Task Checkout_LojaComFreteProprio_FechaComACopia()
    {
        var (free, custom) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        CartWithTwoShops(free, custom);
        ShopRates((free, 0m), (custom, 9.9m));
        var handler = new CheckoutHandler(_carts, _listings, _rates, _publisher, _unitOfWork, _clock);

        var result = await handler.Handle(new CheckoutCommand("pix", null, _customer, "c@tcg.test"), TestContext.Current.CancellationToken);

        Assert.Equal(39.9m, result.Value.Total);
        _publisher.Received(1).Publish(Arg.Is<CheckoutRequested>(e =>
            e.Shipping.Single(s => s.ShopId == free).Fee == 0m && e.Shipping.Single(s => s.ShopId == custom).Fee == 9.9m));
    }

    [Fact]
    public async Task Checkout_MesmaIdempotencyKey_DevolveOMesmoCheckoutSemPublicarDeNovo()
    {
        var listing = _listings.With(CartTests.Listing(price: 10m));
        var cart = ShoppingCart.Create(_customer, _clock.GetUtcNow());
        cart.SetItem(listing, 1, _clock.GetUtcNow());
        _carts.FindAsync(_customer, Arg.Any<CancellationToken>()).Returns(cart);
        var handler = new CheckoutHandler(_carts, _listings, _rates, _publisher, _unitOfWork, _clock);
        var command = new CheckoutCommand("pix", null, _customer, "c@tcg.test", "chave-1");

        var first = await handler.Handle(command, TestContext.Current.CancellationToken);
        var again = await handler.Handle(command, TestContext.Current.CancellationToken);
        var otherKey = await handler.Handle(command with { IdempotencyKey = "chave-2" }, TestContext.Current.CancellationToken);
        var noKey = await handler.Handle(command with { IdempotencyKey = null }, TestContext.Current.CancellationToken);

        Assert.Equal(first.Value, again.Value);
        Assert.Equal(CartErrors.CheckoutInProgress, otherKey.Error);
        Assert.Equal(CartErrors.CheckoutInProgress, noKey.Error);
        _publisher.Received(1).Publish(Arg.Any<CheckoutRequested>());
    }

    [Fact]
    public async Task Checkout_SemCarrinho_Vazio()
    {
        var handler = new CheckoutHandler(_carts, _listings, _rates, _publisher, _unitOfWork, _clock);

        var result = await handler.Handle(new CheckoutCommand("pix", null, _customer, "c@tcg.test"), TestContext.Current.CancellationToken);

        Assert.Equal(CartErrors.Empty, result.Error);
        _publisher.DidNotReceiveWithAnyArgs().Publish(default!);
    }

    [Fact]
    public void CheckoutRequested_Serializa_ComItensEFrete()
    {
        var json = IntegrationEventJson.Serialize(new CheckoutRequested(
            Guid.CreateVersion7(), _clock.GetUtcNow(), Guid.CreateVersion7(), _customer, "c@tcg.test", "pix", null,
            [new CheckoutItem(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), 1, 10m)],
            [new CheckoutShipping(Guid.CreateVersion7(), 15m)], 25m, "BRL"));

        var back = IntegrationEventJson.Deserialize<CheckoutRequested>(json);

        Assert.Equal(25m, back!.Total);
        Assert.Single(back.Items);
        Assert.Contains("\"shipping\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Commands_CorpoComCliente_Ignora()
    {
        var setItem = JsonSerializer.Deserialize<SetCartItemCommand>($$"""{"listingId":"{{Guid.CreateVersion7()}}","quantity":1,"customerId":"{{_customer}}"}""", JsonSerializerOptions.Web);
        var checkout = JsonSerializer.Deserialize<CheckoutCommand>($$"""{"paymentMethod":"pix","customerId":"{{_customer}}","customerEmail":"x@y.z"}""", JsonSerializerOptions.Web);

        Assert.Equal(Guid.Empty, setItem!.CustomerId);
        Assert.Equal((Guid.Empty, string.Empty), (checkout!.CustomerId, checkout.CustomerEmail));
    }

    private sealed class InMemoryListings : ICartListingRepository
    {
        public Dictionary<Guid, CartListing> Items { get; } = [];

        public CartListing With(CartListing listing)
        {
            Items[listing.ListingId] = listing;
            return listing;
        }

        public Task<CartListing?> FindAsync(Guid listingId, CancellationToken cancellationToken) =>
            Task.FromResult(Items.GetValueOrDefault(listingId));

        public Task<IReadOnlyDictionary<Guid, CartListing>> FindManyAsync(IReadOnlyCollection<Guid> listingIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, CartListing>>(Items.Where(p => listingIds.Contains(p.Key)).ToDictionary());

        public void Add(CartListing listing) => Items[listing.ListingId] = listing;
    }
}
