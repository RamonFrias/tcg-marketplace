using BuildingBlocks.Application;
using Cart.Application.Abstractions;
using Cart.Application.UseCases.Shipping;
using Cart.Domain.Carts;
using Cart.Domain.Shipping;
using NSubstitute;

namespace Cart.Tests.Application;

/// <summary>Cópia do frete das lojas no Cart (ADR 0017).</summary>
public class ApplyShippingRateTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Shop = Guid.CreateVersion7();

    private readonly ICartShopRateRepository _rates = Substitute.For<ICartShopRateRepository>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly TimeProvider _clock = Substitute.For<TimeProvider>();

    public ApplyShippingRateTests() => _clock.GetUtcNow().Returns(Now);

    private ApplyShippingRateHandler Handler() => new(_rates, _unitOfWork, _clock);

    private static CartShopRate Rate(decimal fee, int revision) => CartShopRate.Create(Shop, fee, "BRL", revision, Now).Value;

    [Fact]
    public async Task Apply_LojaNova_GuardaACopia()
    {
        var result = await Handler().Handle(new ApplyShippingRateCommand(Shop, 9.9m, "BRL", 1), TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        _rates.Received(1).Add(Arg.Is<CartShopRate>(rate => rate.ShopId == Shop && rate.Fee.Amount == 9.9m && rate.Revision == 1));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Apply_RevisaoMaisNova_Atualiza()
    {
        var existing = Rate(9.9m, 1);
        _rates.FindAsync(Shop, Arg.Any<CancellationToken>()).Returns(existing);

        await Handler().Handle(new ApplyShippingRateCommand(Shop, 0m, "BRL", 2), TestContext.Current.CancellationToken);

        Assert.Equal((0m, 2), (existing.Fee.Amount, existing.Revision));
    }

    [Fact]
    public async Task Apply_RevisaoVelhaOuRepetida_NaoMuda()
    {
        var existing = Rate(9.9m, 3);
        _rates.FindAsync(Shop, Arg.Any<CancellationToken>()).Returns(existing);

        await Handler().Handle(new ApplyShippingRateCommand(Shop, 20m, "BRL", 3), TestContext.Current.CancellationToken);
        await Handler().Handle(new ApplyShippingRateCommand(Shop, 20m, "BRL", 2), TestContext.Current.CancellationToken);

        Assert.Equal(9.9m, existing.Fee.Amount);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(-1, "BRL")]
    [InlineData(10, "USD")]
    public async Task Apply_FreteInvalido_VaiParaADeadLetter(decimal fee, string currency)
    {
        var result = await Handler().Handle(new ApplyShippingRateCommand(Shop, fee, currency, 1), TestContext.Current.CancellationToken);

        Assert.Equal("Cart.InvalidShippingRate", result.Error.Code);
        _rates.DidNotReceiveWithAnyArgs().Add(default!);
    }

    [Fact]
    public async Task ShopFees_LojaSemCopia_UsaOPadrao()
    {
        _rates.FindManyAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, CartShopRate> { [Shop] = Rate(0m, 1) });

        var fees = await ShopFees.LoadAsync(_rates, [Shop, Shop], TestContext.Current.CancellationToken);

        Assert.Equal(0m, fees(Shop).Amount);
        Assert.Equal(ShippingFees.Default, fees(Guid.CreateVersion7()));
        await _rates.Received(1).FindManyAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1), Arg.Any<CancellationToken>());
    }
}
