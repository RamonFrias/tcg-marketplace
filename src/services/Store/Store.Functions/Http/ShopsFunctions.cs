using System.Globalization;
using BuildingBlocks.Application;
using BuildingBlocks.Functions;
using BuildingBlocks.Functions.Security;
using BuildingBlocks.Security;
using FluentValidation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Store.Application.UseCases.Shops;
using Store.Application.UseCases.Shops.GetShop;
using Store.Application.UseCases.Shops.ListShops;
using Store.Application.UseCases.Shops.RegisterShop;

namespace Store.Functions.Http;

/// <summary>Rotas /api/store/shops. Fina: lê a entrada, valida, chama o handler e traduz o resultado.</summary>
public sealed class ShopsFunctions(
    ICommandHandler<RegisterShopCommand, Guid> registerShop,
    IValidator<RegisterShopCommand> registerValidator,
    IQueryHandler<GetShopQuery, ShopResponse> getShop,
    IQueryHandler<GetShopBySlugQuery, ShopResponse> getShopBySlug,
    IQueryHandler<ListShopsQuery, PagedResult<ShopResponse>> listShops,
    IValidator<ListShopsQuery> listValidator)
{
    [Function("RegisterShop")]
    public async Task<IActionResult> Register(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "store/shops")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var (user, denied) = HttpAuth.Authorize(request, AppRoles.Seller);
        if (denied is not null)
        {
            return denied;
        }

        var (command, invalidBody) = await request.ReadJsonAsync<RegisterShopCommand>(cancellationToken);
        if (invalidBody is not null)
        {
            return invalidBody;
        }

        var validation = await registerValidator.ValidateAsync(command!, cancellationToken);
        if (!validation.IsValid)
        {
            return HttpResults.Validation(validation);
        }

        var result = await registerShop.Handle(command! with { OwnerId = user!.Id }, cancellationToken);
        return result.IsSuccess
            ? new CreatedResult($"/api/store/shops/{result.Value}", new { id = result.Value })
            : HttpResults.Problem(result.Error);
    }

    [Function("GetShop")]
    public async Task<IActionResult> Get(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "store/shops/{id:guid}")] HttpRequest request,
        Guid id,
        CancellationToken cancellationToken)
    {
        var result = await getShop.Handle(new GetShopQuery(id), cancellationToken);
        return result.IsSuccess ? new OkObjectResult(result.Value) : HttpResults.Problem(result.Error);
    }

    [Function("GetShopBySlug")]
    public async Task<IActionResult> GetBySlug(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "store/shops/by-slug/{slug}")] HttpRequest request,
        string slug,
        CancellationToken cancellationToken)
    {
        var result = await getShopBySlug.Handle(new GetShopBySlugQuery(slug), cancellationToken);
        return result.IsSuccess ? new OkObjectResult(result.Value) : HttpResults.Problem(result.Error);
    }

    [Function("ListShops")]
    public async Task<IActionResult> List(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "store/shops")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var query = new ListShopsQuery(
            request.Query["state"],
            request.Query["city"],
            request.Query["name"],
            ReadInt(request, "page", 1),
            ReadInt(request, "pageSize", 20));

        var validation = await listValidator.ValidateAsync(query, cancellationToken);
        if (!validation.IsValid)
        {
            return HttpResults.Validation(validation);
        }

        var result = await listShops.Handle(query, cancellationToken);
        return result.IsSuccess ? new OkObjectResult(result.Value) : HttpResults.Problem(result.Error);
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
}
