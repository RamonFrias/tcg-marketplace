using BuildingBlocks.Application;
using Catalog.Application.UseCases.Imports;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.DependencyInjection;

namespace Catalog.Functions.Messaging;

/// <summary>
/// Roda as importações pedidas, uma de cada vez, até não sobrar nenhuma. O timer não dispara de novo enquanto a
/// execução anterior não termina, e o UPDATE com SKIP LOCKED protege contra outra instância.
/// Cada importação ganha um escopo próprio (DbContext novo): o lote descartado de uma falha não vaza para a próxima.
/// </summary>
public sealed class CardImportFunction(IServiceScopeFactory scopes)
{
    [Function("CatalogCardImport")]
    public async Task Run([TimerTrigger("*/10 * * * * *")] TimerInfo timer, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await using var scope = scopes.CreateAsyncScope();
            var runNext = scope.ServiceProvider.GetRequiredService<ICommandHandler<RunNextCardImportCommand, bool>>();
            var result = await runNext.Handle(new RunNextCardImportCommand(), cancellationToken);
            if (result.IsFailure || !result.Value)
            {
                return;
            }
        }
    }
}
