using Inventory.Domain.References;

namespace Inventory.Tests.Domain;

public class KnownReferencesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void KnownShop_Create_DadosValidos_GuardaOsCampos()
    {
        var id = Guid.CreateVersion7();

        var shop = KnownShop.Create(id, "toca-do-dragao", "Toca do Dragão", "Campinas", "SP", Now).Value;

        Assert.Equal(id, shop.ShopId);
        Assert.Equal("toca-do-dragao", shop.Slug);
        Assert.Equal("Toca do Dragão", shop.Name);
        Assert.Equal("Campinas", shop.City);
        Assert.Equal("SP", shop.State);
        Assert.Equal(Now, shop.UpdatedAt);
    }

    [Theory]
    [InlineData(true, "slug", "Nome")]
    [InlineData(false, " ", "Nome")]
    [InlineData(false, "slug", "")]
    public void KnownShop_Create_SemIdSlugOuNome_RetornaErro(bool emptyId, string slug, string name)
    {
        var id = emptyId ? Guid.Empty : Guid.CreateVersion7();

        Assert.Equal(KnownReferenceErrors.InvalidShop, KnownShop.Create(id, slug, name, "Campinas", "SP", Now).Error);
    }

    [Fact]
    public void KnownShop_Update_TrocaOsDados()
    {
        var shop = KnownShop.Create(Guid.CreateVersion7(), "toca", "Toca", "Campinas", "SP", Now).Value;

        shop.Update("toca-nova", "Toca Nova", "Santos", "SP", Now.AddDays(1));

        Assert.Equal("toca-nova", shop.Slug);
        Assert.Equal("Toca Nova", shop.Name);
        Assert.Equal("Santos", shop.City);
        Assert.Equal(Now.AddDays(1), shop.UpdatedAt);
    }

    [Fact]
    public void KnownCard_Create_DadosValidos_GuardaOsCampos()
    {
        var id = Guid.CreateVersion7();

        var card = KnownCard.Create(id, "Magic", "dem1", "Demonstração", "007", "Dragão de Cristal", Now).Value;

        Assert.Equal(id, card.CardId);
        Assert.Equal("Magic", card.Game);
        Assert.Equal("dem1", card.SetCode);
        Assert.Equal("Demonstração", card.SetName);
        Assert.Equal("007", card.CollectorNumber);
        Assert.Equal("Dragão de Cristal", card.Name);
    }

    [Theory]
    [InlineData(true, "Magic", "Nome")]
    [InlineData(false, "", "Nome")]
    [InlineData(false, "Magic", " ")]
    public void KnownCard_Create_SemIdJogoOuNome_RetornaErro(bool emptyId, string game, string name)
    {
        var id = emptyId ? Guid.Empty : Guid.CreateVersion7();

        Assert.Equal(KnownReferenceErrors.InvalidCard, KnownCard.Create(id, game, "dem1", "Demo", "007", name, Now).Error);
    }
}
