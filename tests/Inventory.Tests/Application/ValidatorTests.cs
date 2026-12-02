using BuildingBlocks.Application;
using BuildingBlocks.SharedKernel;
using Inventory.Application.UseCases.Listings;
using Inventory.Application.UseCases.Listings.ChangeListing;
using Inventory.Application.UseCases.Listings.CreateListing;
using Inventory.Application.UseCases.Listings.ListListings;
using Inventory.Domain.Listings;

namespace Inventory.Tests.Application;

public class ValidatorTests
{
    private static readonly CreateListingCommand ValidCommand =
        new(Guid.CreateVersion7(), Guid.CreateVersion7(), "NM", "pt", false, null, 12.5m, 3);

    [Fact]
    public void CreateListing_ComandoValido_Passa()
    {
        Assert.True(new CreateListingValidator().Validate(ValidCommand).IsValid);
    }

    [Fact]
    public void CreateListing_CamposNoLimite_Passa()
    {
        var command = ValidCommand with
        {
            Edition = new string('e', Listing.MaxEditionLength),
            Price = Money.MaxAmount,
            Quantity = Listing.MaxQuantity,
        };

        Assert.True(new CreateListingValidator().Validate(command).IsValid);
    }

    [Fact]
    public void CreateListing_VariosProblemas_ApontaCadaCampo()
    {
        var command = new CreateListingCommand(
            Guid.Empty,
            Guid.Empty,
            "EX",
            "XX",
            false,
            new string('e', Listing.MaxEditionLength + 1),
            0m,
            0);

        var result = new CreateListingValidator().Validate(command);

        var fields = result.Errors.Select(e => e.PropertyName).ToHashSet();
        Assert.Equal(
            ["CardId", "Condition", "Edition", "Language", "Price", "Quantity", "ShopId"],
            fields.Order());
    }

    [Fact]
    public void CreateListing_PrecoAcimaDoTeto_Falha()
    {
        var result = new CreateListingValidator().Validate(ValidCommand with { Price = Money.MaxAmount + 0.01m });

        Assert.Contains(result.Errors, e => e.PropertyName == "Price");
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(-5, false)]
    [InlineData(0.01, true)]
    public void ChangePrice_SoAceitaPrecoPositivo(decimal price, bool valid)
    {
        var result = new ChangeListingPriceValidator().Validate(new ChangeListingPriceCommand(Guid.CreateVersion7(), price));

        Assert.Equal(valid, result.IsValid);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(Listing.MaxQuantity, true)]
    [InlineData(Listing.MaxQuantity + 1, false)]
    public void ChangeStock_AceitaDeZeroAoMaximo(int quantity, bool valid)
    {
        var result = new ChangeListingStockValidator().Validate(new ChangeListingStockCommand(Guid.CreateVersion7(), quantity));

        Assert.Equal(valid, result.IsValid);
    }

    [Fact]
    public void ListListings_FiltrosInvalidos_ApontaCadaCampo()
    {
        var query = new ListListingsQuery(null, null, "EX", "XX", null, false, 0, PagedResult<ListingResponse>.MaxPageSize + 1);

        var result = new ListListingsValidator().Validate(query);

        var fields = result.Errors.Select(e => e.PropertyName).ToHashSet();
        Assert.Equal(["Condition", "Language", "Page", "PageSize"], fields.Order());
    }

    [Fact]
    public void ListListings_SemFiltros_Passa()
    {
        Assert.True(new ListListingsValidator().Validate(new ListListingsQuery(null, null, null, null, null)).IsValid);
    }
}
