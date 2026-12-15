using System.Globalization;
using BuildingBlocks.Application;
using BuildingBlocks.Functions;
using BuildingBlocks.Functions.Security;
using BuildingBlocks.SharedKernel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Notification.Application.UseCases;

namespace Notification.Functions.Http;

/// <summary>Rota /api/notification: os avisos de quem está logado.</summary>
public sealed class NotificationsFunctions(IQueryHandler<ListMyNotificationsQuery, PagedResult<NotificationResponse>> list)
{
    [Function("ListMyNotifications")]
    public async Task<IActionResult> List(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "notification/notifications")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var (user, denied) = HttpAuth.Authorize(request);
        if (denied is not null)
        {
            return denied;
        }

        Guid? customerId = null;
        var rawCustomer = request.Query["customerId"].ToString();
        if (!string.IsNullOrWhiteSpace(rawCustomer))
        {
            if (!Guid.TryParse(rawCustomer, out var parsed))
            {
                return HttpResults.Problem(Error.Validation("Notification.InvalidCustomer", "customerId precisa ser um GUID."));
            }

            customerId = parsed;
        }

        var query = new ListMyNotificationsQuery(user!.ToActor(), customerId, ReadInt(request, "page", 1), ReadInt(request, "pageSize", 20));
        var result = await list.Handle(query, cancellationToken);
        return result.IsSuccess ? new OkObjectResult(result.Value) : HttpResults.Problem(result.Error);
    }

    // Ausente usa o padrão; valor não numérico vira 0 e o handler devolve 400.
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
