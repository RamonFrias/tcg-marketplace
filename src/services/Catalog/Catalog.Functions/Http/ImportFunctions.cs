using BuildingBlocks.Application;
using BuildingBlocks.Functions;
using BuildingBlocks.Functions.Security;
using BuildingBlocks.Security;
using Catalog.Application.UseCases.Imports;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace Catalog.Functions.Http;

/// <summary>
/// Rotas /api/catalog/admin/imports, só para admin. Pedir responde 202 com o endereço para acompanhar; quem importa é o timer
/// <see cref="Messaging.CardImportFunction"/>, fora do tempo limite da requisição HTTP.
/// </summary>
public sealed class ImportFunctions(
    ICommandHandler<RequestCardImportCommand, Guid> requestImport,
    IQueryHandler<GetCardImportQuery, CardImportResponse> getImport)
{
    [Function("RequestCardImport")]
    public async Task<IActionResult> Request(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "catalog/admin/imports/{game}/{set}")] HttpRequest request,
        string game,
        string set,
        CancellationToken cancellationToken)
    {
        var (_, denied) = HttpAuth.Authorize(request, AppRoles.Admin);
        if (denied is not null)
        {
            return denied;
        }

        var result = await requestImport.Handle(new RequestCardImportCommand(game, set), cancellationToken);
        return result.IsSuccess
            ? new AcceptedResult($"/api/catalog/admin/imports/{result.Value}", new { id = result.Value })
            : HttpResults.Problem(result.Error);
    }

    [Function("GetCardImport")]
    public async Task<IActionResult> Get(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "catalog/admin/imports/{id:guid}")] HttpRequest request,
        Guid id,
        CancellationToken cancellationToken)
    {
        var (_, denied) = HttpAuth.Authorize(request, AppRoles.Admin);
        if (denied is not null)
        {
            return denied;
        }

        var result = await getImport.Handle(new GetCardImportQuery(id), cancellationToken);
        return result.IsSuccess ? new OkObjectResult(result.Value) : HttpResults.Problem(result.Error);
    }
}
