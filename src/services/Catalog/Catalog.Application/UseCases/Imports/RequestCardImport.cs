using BuildingBlocks.Application;
using BuildingBlocks.SharedKernel;
using Catalog.Application.Abstractions;
using Catalog.Domain.Cards;
using Catalog.Domain.Imports;

namespace Catalog.Application.UseCases.Imports;

/// <summary>
/// Pede a importação de uma coleção. Responde na hora; o timer faz a importação depois. Pedido repetido de uma coleção
/// que já está na fila ou em andamento devolve o pedido existente, para não chamar a fonte duas vezes.
/// </summary>
public sealed record RequestCardImportCommand(string? Game, string? SetCode) : ICommand<Guid>;

public sealed class RequestCardImportHandler(
    IEnumerable<ICardSource> sources,
    ICardImportRepository imports,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<RequestCardImportCommand, Guid>
{
    public async Task<Result<Guid>> Handle(RequestCardImportCommand command, CancellationToken cancellationToken)
    {
        if (!Games.TryParse(command.Game, out var game))
        {
            return CardErrors.InvalidGame;
        }

        if (!sources.Any(source => source.Game == game))
        {
            return CardImportErrors.UnsupportedGame;
        }

        var requested = CardImport.Request(game, command.SetCode, clock.GetUtcNow());
        if (requested.IsFailure)
        {
            return requested.Error;
        }

        var active = await imports.FindActiveAsync(game, requested.Value.SetCode, cancellationToken);
        if (active is not null)
        {
            return active.Id.Value;
        }

        imports.Add(requested.Value);
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DuplicateKeyException)
        {
            // Outro pedido da mesma coleção entrou entre a consulta e o insert (índice único parcial).
            active = await imports.FindActiveAsync(game, requested.Value.SetCode, cancellationToken);
            if (active is null)
            {
                throw;
            }

            return active.Id.Value;
        }

        return requested.Value.Id.Value;
    }
}
