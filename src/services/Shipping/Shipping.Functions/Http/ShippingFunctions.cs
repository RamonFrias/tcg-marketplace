using BuildingBlocks.Application;
using BuildingBlocks.Functions;
using BuildingBlocks.Functions.Security;
using BuildingBlocks.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Shipping.Application.UseCases;

namespace Shipping.Functions.Http;

/// <summary>Rotas /api/shipping: frete por loja e envios dos pedidos.</summary>
public sealed class ShippingFunctions(
    IQueryHandler<GetShippingRateQuery, ShippingRateResponse> getRate,
    ICommandHandler<SetShippingRateCommand> setRate,
    IQueryHandler<ListOrderShipmentsQuery, IReadOnlyList<ShipmentResponse>> listByOrder,
    IQueryHandler<ListShopShipmentsQuery, IReadOnlyList<ShipmentResponse>> listByShop,
    ICommandHandler<ShipShipmentCommand> ship)
{
    [Function("GetShippingRate")]
    public async Task<IActionResult> GetRate(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "shipping/shops/{shopId:guid}/rate")] HttpRequest request,
        Guid shopId,
        CancellationToken cancellationToken)
    {
        var result = await getRate.Handle(new GetShippingRateQuery(shopId), cancellationToken);
        return result.IsSuccess ? new OkObjectResult(result.Value) : HttpResults.Problem(result.Error);
    }

    [Function("SetShippingRate")]
    public async Task<IActionResult> SetRate(
        [HttpTrigger(AuthorizationLevel.Anonymous, "put", Route = "shipping/shops/{shopId:guid}/rate")] HttpRequest request,
        Guid shopId,
        CancellationToken cancellationToken)
    {
        var (user, denied) = HttpAuth.Authorize(request, AppRoles.Seller);
        if (denied is not null)
        {
            return denied;
        }

        var (body, invalidBody) = await request.ReadJsonAsync<FeeBody>(cancellationToken);
        if (invalidBody is not null)
        {
            return invalidBody;
        }

        var result = await setRate.Handle(new SetShippingRateCommand(shopId, body!.Fee, user!.ToActor()), cancellationToken);
        return result.IsSuccess ? new NoContentResult() : HttpResults.Problem(result.Error);
    }

    [Function("ListOrderShipments")]
    public async Task<IActionResult> ListByOrder(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "shipping/orders/{orderId:guid}/shipments")] HttpRequest request,
        Guid orderId,
        CancellationToken cancellationToken)
    {
        var (user, denied) = HttpAuth.Authorize(request);
        if (denied is not null)
        {
            return denied;
        }

        var result = await listByOrder.Handle(new ListOrderShipmentsQuery(orderId, user!.ToActor()), cancellationToken);
        return result.IsSuccess ? new OkObjectResult(result.Value) : HttpResults.Problem(result.Error);
    }

    [Function("ListShopShipments")]
    public async Task<IActionResult> ListByShop(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "shipping/shops/{shopId:guid}/shipments")] HttpRequest request,
        Guid shopId,
        CancellationToken cancellationToken)
    {
        var (user, denied) = HttpAuth.Authorize(request, AppRoles.Seller);
        if (denied is not null)
        {
            return denied;
        }

        var status = request.Query["status"].FirstOrDefault();
        var result = await listByShop.Handle(new ListShopShipmentsQuery(shopId, user!.ToActor(), status), cancellationToken);
        return result.IsSuccess ? new OkObjectResult(result.Value) : HttpResults.Problem(result.Error);
    }

    [Function("ShipShipment")]
    public async Task<IActionResult> Ship(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "shipping/shipments/{shipmentId:guid}/ship")] HttpRequest request,
        Guid shipmentId,
        CancellationToken cancellationToken)
    {
        var (user, denied) = HttpAuth.Authorize(request, AppRoles.Seller);
        if (denied is not null)
        {
            return denied;
        }

        var (body, invalidBody) = await request.ReadJsonAsync<TrackingBody>(cancellationToken);
        if (invalidBody is not null)
        {
            return invalidBody;
        }

        var result = await ship.Handle(new ShipShipmentCommand(shipmentId, body!.TrackingCode, user!.ToActor()), cancellationToken);
        return result.IsSuccess ? new NoContentResult() : HttpResults.Problem(result.Error);
    }

    private sealed record FeeBody(decimal Fee);

    private sealed record TrackingBody(string TrackingCode);
}
