using Inventory.Domain.Listings;
using Inventory.Domain.Reservations;

namespace Inventory.Tests.Domain;

public class StockReservationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Order = Guid.CreateVersion7();
    private static readonly Guid ListingA = Guid.CreateVersion7();

    private static StockReservation Active() => StockReservation.Reserve(Order, [(ListingA, 2)], Now);

    [Fact]
    public void Reserve_VenceEmVinteMinutos()
    {
        var reservation = Active();

        Assert.Equal((ReservationStatus.Active, Now.AddMinutes(20), Order), (reservation.Status, reservation.ExpiresAt, reservation.OrderId));
        Assert.Equal(2, Assert.Single(reservation.Lines).Quantity);
        Assert.False(reservation.IsExpired(Now.AddMinutes(19)));
        Assert.True(reservation.IsExpired(Now.AddMinutes(20)));
    }

    [Fact]
    public void Reserve_SemPedido_Lanca() =>
        Assert.Throws<ArgumentException>(() => StockReservation.Reserve(Guid.Empty, [(ListingA, 1)], Now));

    [Fact]
    public void Commit_Ativa_EfetivaUmaVezSo()
    {
        var reservation = Active();

        Assert.True(reservation.Commit(Now));
        Assert.False(reservation.Commit(Now));
        Assert.Equal(ReservationStatus.Committed, reservation.Status);
        Assert.Empty(reservation.Release(Now));
        Assert.False(reservation.IsExpired(Now.AddHours(1)));
    }

    [Fact]
    public void Release_Ativa_DevolveAsLinhasUmaVezSo()
    {
        var reservation = Active();

        Assert.Single(reservation.Release(Now));
        Assert.Empty(reservation.Release(Now));
        Assert.Equal((ReservationStatus.Released, 1), (reservation.Status, reservation.Revision));
        Assert.False(reservation.Commit(Now));
    }

    [Fact]
    public void Reject_GuardaOCodigoESemLinhas()
    {
        var reservation = StockReservation.Reject(Order, ReservationErrors.PriceChanged, Now);

        Assert.Equal((ReservationStatus.Rejected, "Inventory.PriceChanged"), (reservation.Status, reservation.RejectionReason));
        Assert.Empty(reservation.Lines);
        Assert.Empty(reservation.Release(Now));
        Assert.Equal(ReservationErrors.PriceChanged, ReservationErrors.Describe(reservation.RejectionReason));
        Assert.Equal(ReservationErrors.InvalidReservation, ReservationErrors.Describe("x"));
    }

    [Fact]
    public void ListingReserve_TiraDoDisponivelEAvancaARevisao()
    {
        var listing = ListingTests.Create(quantity: 3).Value;
        var revision = listing.Revision;

        Assert.True(listing.Reserve(2, Now).IsSuccess);
        Assert.Equal((1, revision + 1), (listing.Quantity, listing.Revision));
        Assert.Equal(ListingErrors.InsufficientStock, listing.Reserve(2, Now).Error);
        Assert.Equal(ListingErrors.InvalidQuantity, listing.Reserve(0, Now).Error);
    }

    [Fact]
    public void ListingRelease_DevolveRespeitandoOTeto()
    {
        var listing = ListingTests.Create(quantity: Listing.MaxQuantity).Value;
        listing.Reserve(5, Now);
        listing.ChangeQuantity(Listing.MaxQuantity, Now);

        listing.Release(5, Now);

        Assert.Equal(Listing.MaxQuantity, listing.Quantity);
        Assert.Throws<ArgumentOutOfRangeException>(() => listing.Release(0, Now));
    }
}
