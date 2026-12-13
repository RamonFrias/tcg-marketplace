using BuildingBlocks.Application;
using Cart.Application.Abstractions;
using Cart.Application.UseCases.Carts;
using Cart.Domain.Carts;
using Cart.Domain.Listings;
using Cart.Tests.Domain;
using NSubstitute;

namespace Cart.Tests.Application;

/// <summary>Fim do checkout no carrinho: confirmado tira o comprado, cancelado destrava.</summary>
public class CheckoutOutcomeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    private readonly ICartRepository _carts = Substitute.For<ICartRepository>();
    private readonly IInbox _inbox = Substitute.For<IInbox>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly TimeProvider _clock = Substitute.For<TimeProvider>();
    private readonly Guid _customer = Guid.CreateVersion7();
    private readonly CartListing _bought = CartTests.Listing();
    private readonly CartListing _other = CartTests.Listing();
    private readonly ShoppingCart _cart;
    private readonly Guid _checkoutId;

    public CheckoutOutcomeTests()
    {
        _clock.GetUtcNow().Returns(Now);
        _cart = ShoppingCart.Create(_customer, Now);
        _cart.SetItem(_bought, 1, Now);
        _carts.FindAsync(_customer, Arg.Any<CancellationToken>()).Returns(_cart);
        _checkoutId = _cart.StartCheckout(_ => _bought, _ => ShippingFees.Default, PaymentMethod.Pix, null, Now).Value.CheckoutId;
    }

    [Fact]
    public async Task Confirmado_TiraOCompradoEDestrava()
    {
        var command = new CompleteCheckoutCommand(Guid.CreateVersion7(), _customer, _checkoutId, [_bought.ListingId]);

        await new CompleteCheckoutHandler(_carts, _inbox, _unitOfWork, _clock).Handle(command, TestContext.Current.CancellationToken);

        Assert.Empty(_cart.Items);
        Assert.Null(_cart.PendingCheckoutId);
        _inbox.Received(1).MarkProcessed(command.MessageId, CompleteCheckoutHandler.Consumer);
    }

    [Fact]
    public async Task Cancelado_DestravaComOsItens()
    {
        await new ReleaseCheckoutHandler(_carts, _inbox, _unitOfWork, _clock)
            .Handle(new ReleaseCheckoutCommand(Guid.CreateVersion7(), _customer, _checkoutId), TestContext.Current.CancellationToken);

        Assert.Single(_cart.Items);
        Assert.False(_cart.HasPendingCheckout(Now));
        Assert.True(_cart.SetItem(_other, 1, Now).IsSuccess);
    }

    [Fact]
    public void Cancelado_DeOutroCheckout_NaoDestrava()
    {
        Assert.False(_cart.ReleaseCheckout(Guid.CreateVersion7(), Now));
        Assert.True(_cart.HasPendingCheckout(Now));
    }

    [Fact]
    public void Confirmado_DeCheckoutAntigo_TiraSoOCompradoSemMexerNaTravaAtual()
    {
        var revision = _cart.Revision;

        Assert.True(_cart.CompleteCheckout(Guid.CreateVersion7(), [_bought.ListingId], Now));

        Assert.Empty(_cart.Items);
        Assert.Equal(_checkoutId, _cart.PendingCheckoutId);
        Assert.Equal(revision + 1, _cart.Revision);
        Assert.False(_cart.CompleteCheckout(Guid.CreateVersion7(), [_bought.ListingId], Now));
    }

    [Fact]
    public async Task MensagemRepetida_NaoFazNada()
    {
        var command = new ReleaseCheckoutCommand(Guid.CreateVersion7(), _customer, _checkoutId);
        _inbox.HasProcessedAsync(command.MessageId, ReleaseCheckoutHandler.Consumer, Arg.Any<CancellationToken>()).Returns(true);

        await new ReleaseCheckoutHandler(_carts, _inbox, _unitOfWork, _clock).Handle(command, TestContext.Current.CancellationToken);

        Assert.True(_cart.HasPendingCheckout(Now));
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ClienteSemCarrinho_SoMarcaNoInbox()
    {
        var command = new CompleteCheckoutCommand(Guid.CreateVersion7(), Guid.CreateVersion7(), _checkoutId, [_bought.ListingId]);

        var result = await new CompleteCheckoutHandler(_carts, _inbox, _unitOfWork, _clock).Handle(command, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        _inbox.Received(1).MarkProcessed(command.MessageId, CompleteCheckoutHandler.Consumer);
    }
}
