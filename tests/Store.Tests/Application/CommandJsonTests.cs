using System.Text.Json;
using Store.Application.UseCases.Shops.RegisterShop;

namespace Store.Tests.Application;

/// <summary>O dono vem do token, nunca do corpo: o JSON da requisição não consegue preencher OwnerId.</summary>
public class CommandJsonTests
{
    [Fact]
    public void RegisterShopCommand_CorpoComOwnerId_Ignora()
    {
        var json = """{"name":"Loja","city":"Recife","state":"PE","ownerId":"0193f1a0-0000-7000-8000-000000000001"}""";

        var command = JsonSerializer.Deserialize<RegisterShopCommand>(json, JsonSerializerOptions.Web);

        Assert.Equal("Loja", command!.Name);
        Assert.Null(command.OwnerId);
    }
}
