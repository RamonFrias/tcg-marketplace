namespace Inventory.Domain.Listings;

public readonly record struct ListingId(Guid Value)
{
    public static ListingId New() => new(Guid.CreateVersion7());

    public override string ToString() => Value.ToString();
}
