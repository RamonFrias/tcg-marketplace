using System.Globalization;
using BuildingBlocks.Application;
using BuildingBlocks.Functions;
using BuildingBlocks.Functions.Security;
using BuildingBlocks.Security;
using BuildingBlocks.SharedKernel;
using FluentValidation;
using Inventory.Application.UseCases.Listings;
using Inventory.Application.UseCases.Listings.ChangeListing;
using Inventory.Application.UseCases.Listings.CreateListing;
using Inventory.Application.UseCases.Listings.GetListing;
using Inventory.Application.UseCases.Listings.ListListings;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace Inventory.Functions.Http;

/// <summary>Rotas /api/inventory/listings. Fina: lê a entrada, valida, chama o handler e traduz o resultado.</summary>
public sealed class ListingsFunctions(
    ICommandHandler<CreateListingCommand, Guid> createListing,
    IValidator<CreateListingCommand> createValidator,
    ICommandHandler<ChangeListingPriceCommand> changePrice,
    IValidator<ChangeListingPriceCommand> priceValidator,
    ICommandHandler<ChangeListingStockCommand> changeStock,
    IValidator<ChangeListingStockCommand> stockValidator,
    IQueryHandler<GetListingQuery, ListingResponse> getListing,
    IQueryHandler<ListListingsQuery, PagedResult<ListingResponse>> listListings,
    IValidator<ListListingsQuery> listValidator)
{
    [Function("CreateListing")]
    public async Task<IActionResult> Create(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "inventory/listings")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var (user, denied) = HttpAuth.Authorize(request, AppRoles.Seller);
        if (denied is not null)
        {
            return denied;
        }

        var (command, invalidBody) = await request.ReadJsonAsync<CreateListingCommand>(cancellationToken);
        if (invalidBody is not null)
        {
            return invalidBody;
        }

        var validation = await createValidator.ValidateAsync(command!, cancellationToken);
        if (!validation.IsValid)
        {
            return HttpResults.Validation(validation);
        }

        var result = await createListing.Handle(command! with { Actor = user!.ToActor() }, cancellationToken);
        return result.IsSuccess
            ? new CreatedResult($"/api/inventory/listings/{result.Value}", new { id = result.Value })
            : HttpResults.Problem(result.Error);
    }

    [Function("GetListing")]
    public async Task<IActionResult> Get(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "inventory/listings/{id:guid}")] HttpRequest request,
        Guid id,
        CancellationToken cancellationToken)
    {
        var result = await getListing.Handle(new GetListingQuery(id), cancellationToken);
        return result.IsSuccess ? new OkObjectResult(result.Value) : HttpResults.Problem(result.Error);
    }

    [Function("ListListings")]
    public async Task<IActionResult> List(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "inventory/listings")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var (cardId, badCard) = ReadGuid(request, "cardId");
        var (shopId, badShop) = ReadGuid(request, "shopId");
        var (foil, badFoil) = ReadBool(request, "foil");
        var (inStock, badInStock) = ReadBool(request, "inStock");
        var badParameter = badCard ?? badShop ?? badFoil ?? badInStock;
        if (badParameter is not null)
        {
            return HttpResults.Problem(badParameter);
        }

        var query = new ListListingsQuery(
            cardId,
            shopId,
            request.Query["condition"],
            request.Query["language"],
            foil,
            inStock ?? false,
            ReadInt(request, "page", 1),
            ReadInt(request, "pageSize", 20));

        var validation = await listValidator.ValidateAsync(query, cancellationToken);
        if (!validation.IsValid)
        {
            return HttpResults.Validation(validation);
        }

        var result = await listListings.Handle(query, cancellationToken);
        return result.IsSuccess ? new OkObjectResult(result.Value) : HttpResults.Problem(result.Error);
    }

    [Function("ChangeListingPrice")]
    public async Task<IActionResult> ChangePrice(
        [HttpTrigger(AuthorizationLevel.Anonymous, "put", Route = "inventory/listings/{id:guid}/price")] HttpRequest request,
        Guid id,
        CancellationToken cancellationToken)
    {
        var (user, denied) = HttpAuth.Authorize(request, AppRoles.Seller);
        if (denied is not null)
        {
            return denied;
        }

        var (body, invalidBody) = await request.ReadJsonAsync<PriceBody>(cancellationToken);
        if (invalidBody is not null)
        {
            return invalidBody;
        }

        var command = new ChangeListingPriceCommand(id, body!.Price, user!.ToActor());
        var validation = await priceValidator.ValidateAsync(command, cancellationToken);
        if (!validation.IsValid)
        {
            return HttpResults.Validation(validation);
        }

        var result = await changePrice.Handle(command, cancellationToken);
        return result.IsSuccess ? new NoContentResult() : HttpResults.Problem(result.Error);
    }

    [Function("ChangeListingStock")]
    public async Task<IActionResult> ChangeStock(
        [HttpTrigger(AuthorizationLevel.Anonymous, "put", Route = "inventory/listings/{id:guid}/stock")] HttpRequest request,
        Guid id,
        CancellationToken cancellationToken)
    {
        var (user, denied) = HttpAuth.Authorize(request, AppRoles.Seller);
        if (denied is not null)
        {
            return denied;
        }

        var (body, invalidBody) = await request.ReadJsonAsync<StockBody>(cancellationToken);
        if (invalidBody is not null)
        {
            return invalidBody;
        }

        var command = new ChangeListingStockCommand(id, body!.Quantity, user!.ToActor());
        var validation = await stockValidator.ValidateAsync(command, cancellationToken);
        if (!validation.IsValid)
        {
            return HttpResults.Validation(validation);
        }

        var result = await changeStock.Handle(command, cancellationToken);
        return result.IsSuccess ? new NoContentResult() : HttpResults.Problem(result.Error);
    }

    // Ausente usa o padrão; valor não numérico vira 0 e o validador devolve 400 apontando o campo.
    private static int ReadInt(HttpRequest request, string name, int fallback)
    {
        var raw = request.Query[name].ToString();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;
    }

    private static (Guid? Value, Error? Error) ReadGuid(HttpRequest request, string name)
    {
        var raw = request.Query[name].ToString();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return (null, null);
        }

        return Guid.TryParse(raw, out var value)
            ? (value, null)
            : (null, Error.Validation($"Request.Invalid{name}", $"O parâmetro {name} precisa ser um id (GUID)."));
    }

    private static (bool? Value, Error? Error) ReadBool(HttpRequest request, string name)
    {
        var raw = request.Query[name].ToString();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return (null, null);
        }

        return bool.TryParse(raw, out var value)
            ? (value, null)
            : (null, Error.Validation($"Request.Invalid{name}", $"O parâmetro {name} aceita true ou false."));
    }

    private sealed record PriceBody(decimal Price);

    private sealed record StockBody(int Quantity);
}
