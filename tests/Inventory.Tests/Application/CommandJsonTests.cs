using System.Text.Json;
using Inventory.Application.UseCases.Listings.ChangeListing;
using Inventory.Application.UseCases.Listings.CreateListing;

namespace Inventory.Tests.Application;

/// <summary>Quem pede vem do token, nunca do corpo: o JSON da requisição não consegue se passar por admin.</summary>
public class CommandJsonTests
{
    private const string Actor = """ "actor":{"userId":"0193f1a0-0000-7000-8000-000000000001","isAdmin":true} """;

    [Fact]
    public void CreateListingCommand_CorpoComActor_Ignora()
    {
        var json = $$"""{"shopId":"0193f1a0-0000-7000-8000-000000000002","cardId":"0193f1a0-0000-7000-8000-000000000003","condition":"NM","language":"PT","foil":false,"price":10,"quantity":1,{{Actor}}}""";

        var command = JsonSerializer.Deserialize<CreateListingCommand>(json, JsonSerializerOptions.Web);

        Assert.Equal(10m, command!.Price);
        Assert.Null(command.Actor);
    }

    [Fact]
    public void ChangeListingCommands_CorpoComActor_Ignora()
    {
        var price = JsonSerializer.Deserialize<ChangeListingPriceCommand>($$"""{"price":9.5,{{Actor}}}""", JsonSerializerOptions.Web);
        var stock = JsonSerializer.Deserialize<ChangeListingStockCommand>($$"""{"quantity":2,{{Actor}}}""", JsonSerializerOptions.Web);

        Assert.Equal((9.5m, 2), (price!.Price, stock!.Quantity));
        Assert.Null(price.Actor);
        Assert.Null(stock.Actor);
    }
}
