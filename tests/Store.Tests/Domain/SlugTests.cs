using Store.Domain.Shops;

namespace Store.Tests.Domain;

public class SlugTests
{
    [Theory]
    [InlineData("toca-do-dragao")]
    [InlineData("abc")]
    [InlineData("loja-123")]
    [InlineData("a1b")]
    public void Create_FormatoValido_Aceita(string value)
    {
        var result = Slug.Create(value);

        Assert.True(result.IsSuccess);
        Assert.Equal(value, result.Value.Value);
    }

    [Fact]
    public void Create_MaiusculasEEspacosNasPontas_Normaliza()
    {
        Assert.Equal("toca-do-dragao", Slug.Create("  Toca-Do-Dragao ").Value.Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("ab")]
    [InlineData("toca do dragao")]
    [InlineData("toca_do_dragao")]
    [InlineData("-toca")]
    [InlineData("toca-")]
    [InlineData("toca--dragao")]
    [InlineData("dragão")]
    public void Create_FormatoInvalido_RetornaErro(string value)
    {
        Assert.Equal(ShopErrors.InvalidSlug, Slug.Create(value).Error);
    }

    [Fact]
    public void Create_NoLimiteDeTamanho_Aceita()
    {
        Assert.True(Slug.Create(new string('a', Slug.MaxLength)).IsSuccess);
    }

    [Fact]
    public void Create_AcimaDoLimite_RetornaErro()
    {
        Assert.Equal(ShopErrors.InvalidSlug, Slug.Create(new string('a', Slug.MaxLength + 1)).Error);
    }

    [Theory]
    [InlineData("Toca do Dragão", "toca-do-dragao")]
    [InlineData("  Cartas & Cia.  ", "cartas-cia")]
    [InlineData("Pokémon Center São Paulo", "pokemon-center-sao-paulo")]
    [InlineData("Loja_42 -- Oficial!", "loja-42-oficial")]
    public void FromName_GeraSlugSemAcentoNemSimbolo(string name, string expected)
    {
        Assert.Equal(expected, Slug.FromName(name).Value.Value);
    }

    [Fact]
    public void FromName_NomeLongo_CortaNoLimiteSemHifenNoFim()
    {
        var name = new string('a', Slug.MaxLength - 1) + " bcd";

        var slug = Slug.FromName(name).Value.Value;

        Assert.True(slug.Length <= Slug.MaxLength);
        Assert.False(slug.EndsWith('-'));
    }

    [Theory]
    [InlineData("AB")]
    [InlineData("!!!")]
    [InlineData("")]
    public void FromName_SemCaracteresSuficientes_RetornaErro(string name)
    {
        Assert.Equal(ShopErrors.InvalidSlug, Slug.FromName(name).Error);
    }
}
