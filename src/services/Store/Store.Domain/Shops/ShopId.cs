namespace Store.Domain.Shops;

public readonly record struct ShopId(Guid Value)
{
    public static ShopId New() => new(Guid.CreateVersion7());

    public override string ToString() => Value.ToString();
}
