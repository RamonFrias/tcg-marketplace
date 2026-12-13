using BuildingBlocks.Application;
using BuildingBlocks.Functions;
using BuildingBlocks.Functions.Security;
using Cart.Application.UseCases.Carts;
using FluentValidation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace Cart.Functions.Http;

/// <summary>Rotas /api/cart: o carrinho é sempre o do usuário do token (qualquer papel pode comprar).</summary>
public sealed class CartFunctions(
    IQueryHandler<GetCartQuery, CartResponse> getCart,
    ICommandHandler<SetCartItemCommand> setItem,
    IValidator<SetCartItemCommand> setItemValidator,
    ICommandHandler<RemoveCartItemCommand> removeItem,
    ICommandHandler<CheckoutCommand, CheckoutResponse> checkout,
    IValidator<CheckoutCommand> checkoutValidator)
{
    [Function("GetCart")]
    public async Task<IActionResult> Get(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "cart")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var (user, denied) = HttpAuth.Authorize(request);
        if (denied is not null)
        {
            return denied;
        }

        var result = await getCart.Handle(new GetCartQuery(user!.Id), cancellationToken);
        return result.IsSuccess ? new OkObjectResult(result.Value) : HttpResults.Problem(result.Error);
    }

    [Function("SetCartItem")]
    public async Task<IActionResult> SetItem(
        [HttpTrigger(AuthorizationLevel.Anonymous, "put", Route = "cart/items/{listingId:guid}")] HttpRequest request,
        Guid listingId,
        CancellationToken cancellationToken)
    {
        var (user, denied) = HttpAuth.Authorize(request);
        if (denied is not null)
        {
            return denied;
        }

        var (body, invalidBody) = await request.ReadJsonAsync<QuantityBody>(cancellationToken);
        if (invalidBody is not null)
        {
            return invalidBody;
        }

        var command = new SetCartItemCommand(listingId, body!.Quantity, user!.Id);
        var validation = await setItemValidator.ValidateAsync(command, cancellationToken);
        if (!validation.IsValid)
        {
            return HttpResults.Validation(validation);
        }

        var result = await setItem.Handle(command, cancellationToken);
        return result.IsSuccess ? new NoContentResult() : HttpResults.Problem(result.Error);
    }

    [Function("RemoveCartItem")]
    public async Task<IActionResult> RemoveItem(
        [HttpTrigger(AuthorizationLevel.Anonymous, "delete", Route = "cart/items/{listingId:guid}")] HttpRequest request,
        Guid listingId,
        CancellationToken cancellationToken)
    {
        var (user, denied) = HttpAuth.Authorize(request);
        if (denied is not null)
        {
            return denied;
        }

        var result = await removeItem.Handle(new RemoveCartItemCommand(user!.Id, listingId), cancellationToken);
        return result.IsSuccess ? new NoContentResult() : HttpResults.Problem(result.Error);
    }

    [Function("Checkout")]
    public async Task<IActionResult> Checkout(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "cart/checkout")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var (user, denied) = HttpAuth.Authorize(request);
        if (denied is not null)
        {
            return denied;
        }

        var (body, invalidBody) = await request.ReadJsonAsync<CheckoutCommand>(cancellationToken);
        if (invalidBody is not null)
        {
            return invalidBody;
        }

        var command = body! with
        {
            CustomerId = user!.Id,
            CustomerEmail = user.Email,
            IdempotencyKey = request.Headers["Idempotency-Key"].ToString() is { Length: > 0 } key ? key : null,
        };
        var validation = await checkoutValidator.ValidateAsync(command, cancellationToken);
        if (!validation.IsValid)
        {
            return HttpResults.Validation(validation);
        }

        var result = await checkout.Handle(command, cancellationToken);
        return result.IsSuccess
            ? new AcceptedResult($"/api/ordering/orders/{result.Value.CheckoutId}", result.Value)
            : HttpResults.Problem(result.Error);
    }

    private sealed record QuantityBody(int Quantity);
}
