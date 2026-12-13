using BuildingBlocks.Application;
using BuildingBlocks.Functions;
using BuildingBlocks.Functions.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Ordering.Application.UseCases.Orders;

namespace Ordering.Functions.Http;

/// <summary>Rotas /api/ordering. O pedido nasce do checkout do Cart (evento), não de uma rota.</summary>
public sealed class OrdersFunctions(
    IQueryHandler<GetOrderQuery, OrderResponse> getOrder,
    IQueryHandler<ListMyOrdersQuery, IReadOnlyList<OrderResponse>> listMine)
{
    [Function("GetOrder")]
    public async Task<IActionResult> Get(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "ordering/orders/{orderId:guid}")] HttpRequest request,
        Guid orderId,
        CancellationToken cancellationToken)
    {
        var (user, denied) = HttpAuth.Authorize(request);
        if (denied is not null)
        {
            return denied;
        }

        var result = await getOrder.Handle(new GetOrderQuery(orderId, user!.ToActor()), cancellationToken);
        return result.IsSuccess ? new OkObjectResult(result.Value) : HttpResults.Problem(result.Error);
    }

    [Function("ListMyOrders")]
    public async Task<IActionResult> ListMine(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "ordering/orders")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var (user, denied) = HttpAuth.Authorize(request);
        if (denied is not null)
        {
            return denied;
        }

        var result = await listMine.Handle(new ListMyOrdersQuery(user!.ToActor()), cancellationToken);
        return result.IsSuccess ? new OkObjectResult(result.Value) : HttpResults.Problem(result.Error);
    }
}
