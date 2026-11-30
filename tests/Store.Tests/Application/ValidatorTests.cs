using Store.Application.UseCases.Shops.ListShops;
using Store.Application.UseCases.Shops.RegisterShop;
using Store.Domain.Shops;

namespace Store.Tests.Application;

public class ValidatorTests
{
    private static readonly RegisterShopCommand ValidCommand =
        new("Toca do Dragão", null, "Campinas", "SP", "Cards avulsos.");

    [Fact]
    public void RegisterShop_ComandoValido_Passa()
    {
        Assert.True(new RegisterShopValidator().Validate(ValidCommand).IsValid);
    }

    [Fact]
    public void RegisterShop_CamposNoLimite_Passa()
    {
        var command = ValidCommand with
        {
            Name = new string('a', Shop.MaxNameLength),
            Slug = new string('s', Slug.MaxLength),
            City = new string('c', Shop.MaxCityLength),
            Description = new string('d', Shop.MaxDescriptionLength),
        };

        Assert.True(new RegisterShopValidator().Validate(command).IsValid);
    }

    [Fact]
    public void RegisterShop_VariosProblemas_ApontaCadaCampo()
    {
        var command = new RegisterShopCommand("", "slug com espaço", " ", "XX", new string('d', Shop.MaxDescriptionLength + 1));

        var result = new RegisterShopValidator().Validate(command);

        var fields = result.Errors.Select(e => e.PropertyName).ToHashSet();
        Assert.Equal(
            new HashSet<string>
            {
                nameof(RegisterShopCommand.Name),
                nameof(RegisterShopCommand.Slug),
                nameof(RegisterShopCommand.City),
                nameof(RegisterShopCommand.State),
                nameof(RegisterShopCommand.Description),
            },
            fields);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("city")]
    public void RegisterShop_CampoAcimaDoLimite_Falha(string field)
    {
        var command = field == "name"
            ? ValidCommand with { Name = new string('a', Shop.MaxNameLength + 1) }
            : ValidCommand with { City = new string('c', Shop.MaxCityLength + 1) };

        Assert.False(new RegisterShopValidator().Validate(command).IsValid);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 100)]
    public void ListShops_PaginaValida_Passa(int page, int pageSize)
    {
        Assert.True(new ListShopsValidator().Validate(new ListShopsQuery(null, null, null, page, pageSize)).IsValid);
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    [InlineData(10_001, 20)]
    public void ListShops_PaginaForaDoLimite_Falha(int page, int pageSize)
    {
        Assert.False(new ListShopsValidator().Validate(new ListShopsQuery(null, null, null, page, pageSize)).IsValid);
    }

    [Fact]
    public void ListShops_EstadoDesconhecido_Falha()
    {
        Assert.False(new ListShopsValidator().Validate(new ListShopsQuery("XX", null, null, 1, 20)).IsValid);
    }
}
