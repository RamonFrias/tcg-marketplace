using Store.Infrastructure.Seed;

namespace Store.Tests.Infrastructure;

public class StoreSeedTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Load_TemLojas()
    {
        Assert.True(StoreSeed.Load().Count >= 5);
    }

    [Fact]
    public void Load_TodaLojaDoSeedEhValidaNoDominio()
    {
        var failures = StoreSeed.Load()
            .Select(s => (s, result: s.ToShop(Now)))
            .Where(x => x.result.IsFailure)
            .Select(x => $"{x.s.Name}: {x.result.Error.Code}")
            .ToList();

        Assert.Empty(failures);
    }

    [Fact]
    public void Load_NaoRepeteSlug()
    {
        var slugs = StoreSeed.Load().Select(s => s.ToShop(Now).Value.Slug.Value).ToList();

        Assert.Equal(slugs.Count, slugs.Distinct().Count());
    }

    [Fact]
    public void Load_CobreMaisDeUmEstado()
    {
        var states = StoreSeed.Load().Select(s => s.ToShop(Now).Value.State).Distinct().Count();

        Assert.True(states >= 3, $"O seed tem lojas em {states} UF(s).");
    }
}
