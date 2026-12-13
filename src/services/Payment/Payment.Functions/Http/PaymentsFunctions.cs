using BuildingBlocks.Application;
using BuildingBlocks.Functions;
using BuildingBlocks.Functions.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Payment.Application.UseCases.Payments;

namespace Payment.Functions.Http;

/// <summary>Rotas /api/payment. A cobrança em si não tem rota: entra pelo evento PaymentRequested da saga.</summary>
public sealed class PaymentsFunctions(IQueryHandler<GetPaymentByOrderQuery, PaymentResponse> getByOrder)
{
    [Function("GetPaymentByOrder")]
    public async Task<IActionResult> GetByOrder(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "payment/payments/by-order/{orderId:guid}")] HttpRequest request,
        Guid orderId,
        CancellationToken cancellationToken)
    {
        var (user, denied) = HttpAuth.Authorize(request);
        if (denied is not null)
        {
            return denied;
        }

        var result = await getByOrder.Handle(new GetPaymentByOrderQuery(orderId, user!.ToActor()), cancellationToken);
        return result.IsSuccess ? new OkObjectResult(result.Value) : HttpResults.Problem(result.Error);
    }
}
