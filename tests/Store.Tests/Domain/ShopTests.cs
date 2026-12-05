using BuildingBlocks.SharedKernel;
using Store.Domain.Shops;

namespace Store.Tests.Domain;

public class ShopTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    private static Result<Shop> Create(
        string name = " Toca do Dragão ",
        string? slug = null,
        string city = " Campinas ",
        string state = "sp",
        string? description = " Cards avulsos e boosters. ") =>
        Shop.Create(name, slug, city, state, description, Now);

    [Fact]
    public void Create_ComDono_GuardaODono()
    {
        var owner = Guid.CreateVersion7();

        var shop = Shop.Create("Loja", null, "Recife", "PE", null, Now, owner).Value;

        Assert.Equal(owner, shop.OwnerId);
    }

    [Fact]
    public void Create_SemDonoOuGuidVazio_FicaSemDono()
    {
        Assert.Null(Create().Value.OwnerId);
        Assert.Null(Shop.Create("Loja", null, "Recife", "PE", null, Now, Guid.Empty).Value.OwnerId);
    }

    [Fact]
    public void Create_DadosValidos_NormalizaOsCampos()
    {
        var shop = Create().Value;

        Assert.Equal("Toca do Dragão", shop.Name);
        Assert.Equal("toca-do-dragao", shop.Slug.Value);
        Assert.Equal("Campinas", shop.City);
        Assert.Equal("SP", shop.State);
        Assert.Equal("Cards avulsos e boosters.", shop.Description);
        Assert.Equal(Now, shop.RegisteredAt);
    }

    [Fact]
    public void Create_ComSlugInformado_UsaOSlugEmVezDoNome()
    {
        var shop = Create(slug: "Toca-Campinas").Value;

        Assert.Equal("toca-campinas", shop.Slug.Value);
    }

    [Fact]
    public void Create_SlugInformadoInvalido_RetornaErroSemGerarPeloNome()
    {
        Assert.Equal(ShopErrors.InvalidSlug, Create(slug: "toca campinas").Error);
    }

    [Fact]
    public void Create_SlugEmBranco_GeraPeloNome()
    {
        Assert.Equal("toca-do-dragao", Create(slug: "  ").Value.Slug.Value);
    }

    [Fact]
    public void Create_DescricaoEmBranco_FicaNula()
    {
        Assert.Null(Create(description: "   ").Value.Description);
    }

    [Fact]
    public void Create_DadosValidos_GeraIdNovoACadaLoja()
    {
        Assert.NotEqual(Create().Value.Id, Create().Value.Id);
        Assert.NotEqual(Guid.Empty, Create().Value.Id.Value);
    }

    [Fact]
    public void Create_DadosValidos_RegistraEventoShopRegistered()
    {
        var shop = Create().Value;

        var registered = Assert.IsType<ShopRegistered>(Assert.Single(shop.DomainEvents));
        Assert.Equal(new ShopRegistered(shop.Id, shop.Slug.Value, shop.Name, Now), registered);
    }

    [Theory]
    [InlineData("", "Campinas", "SP", "Shop.NameRequired")]
    [InlineData("Toca", " ", "SP", "Shop.CityRequired")]
    [InlineData("Toca do Dragão", "Campinas", "XX", "Shop.InvalidState")]
    [InlineData("Toca do Dragão", "Campinas", "", "Shop.InvalidState")]
    public void Create_CampoInvalido_RetornaErroDeValidacao(string name, string city, string state, string expectedCode)
    {
        var result = Create(name: name, city: city, state: state);

        Assert.True(result.IsFailure);
        Assert.Equal(expectedCode, result.Error.Code);
    }

    [Fact]
    public void Create_NomeCurtoDemaisParaGerarSlug_PedeOSlug()
    {
        Assert.Equal(ShopErrors.InvalidSlug, Create(name: "AB").Error);
        Assert.True(Create(name: "AB", slug: "ab-cards").IsSuccess);
    }

    [Theory]
    [InlineData(Shop.MaxNameLength, Shop.MaxCityLength, Shop.MaxDescriptionLength)]
    public void Create_CamposNoLimiteDeTamanho_Aceita(int nameLength, int cityLength, int descriptionLength)
    {
        var result = Create(
            name: new string('a', nameLength),
            slug: "loja-no-limite",
            city: new string('c', cityLength),
            description: new string('d', descriptionLength));

        Assert.True(result.IsSuccess);
    }

    [Theory]
    [InlineData("name", "Shop.NameTooLong")]
    [InlineData("city", "Shop.CityTooLong")]
    [InlineData("description", "Shop.DescriptionTooLong")]
    public void Create_CampoAcimaDoLimite_RetornaErro(string field, string expectedCode)
    {
        var result = field switch
        {
            "name" => Create(name: new string('a', Shop.MaxNameLength + 1), slug: "loja"),
            "city" => Create(city: new string('c', Shop.MaxCityLength + 1)),
            _ => Create(description: new string('d', Shop.MaxDescriptionLength + 1)),
        };

        Assert.Equal(expectedCode, result.Error.Code);
    }
}
