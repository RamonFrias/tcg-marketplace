using BuildingBlocks.Application;
using Microsoft.Azure.Functions.Worker;
using Search.Application.UseCases.Reindex;

namespace Search.Functions.Messaging;

/// <summary>
/// A cada 5 segundos refaz no OpenSearch os documentos dos cards pedidos na fila. Com o OpenSearch fora, a execução
/// falha, o runtime registra o erro e os pedidos ficam para a próxima.
/// </summary>
public sealed class ReindexFunction(ICommandHandler<ReindexPendingCommand, int> reindex)
{
    [Function("SearchReindex")]
    public Task Run([TimerTrigger("*/5 * * * * *")] TimerInfo timer, CancellationToken cancellationToken) =>
        reindex.Handle(new ReindexPendingCommand(), cancellationToken);
}
