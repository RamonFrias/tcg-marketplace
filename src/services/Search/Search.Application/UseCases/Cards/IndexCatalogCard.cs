using BuildingBlocks.Application;
using BuildingBlocks.SharedKernel;
using Search.Application.Abstractions;
using Search.Domain.Cards;

namespace Search.Application.UseCases.Cards;

/// <summary>Um card chegou do Catalog (evento CardRegistered).</summary>
public sealed record IndexCatalogCardCommand(
    Guid CardId,
    string Game,
    string SetCode,
    string SetName,
    string CollectorNumber,
    string Name,
    string Rarity,
    string? ImageUrl) : ICommand;

/// <summary>
/// Grava a cópia do card e pede a reindexação. Idempotente sem Inbox: aplicar o mesmo evento duas vezes dá no
/// mesmo estado. Grava antes de pedir: se cair entre os dois, a reentrega grava de novo e pede.
/// </summary>
public sealed class IndexCatalogCardHandler(
    ISearchStore store,
    IReindexQueue queue,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<IndexCatalogCardCommand>
{
    public async Task<Result> Handle(IndexCatalogCardCommand command, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var valid = CatalogCard.Create(
            command.CardId,
            command.Game,
            command.SetCode,
            command.SetName,
            command.CollectorNumber,
            command.Name,
            command.Rarity,
            command.ImageUrl,
            now);
        if (valid.IsFailure)
        {
            return Result.Failure(valid.Error);
        }

        var existing = await store.FindCardAsync(command.CardId, cancellationToken);
        if (existing is null)
        {
            store.AddCard(valid.Value);
        }
        else
        {
            existing.Update(
                command.Game,
                command.SetCode,
                command.SetName,
                command.CollectorNumber,
                command.Name,
                command.Rarity,
                command.ImageUrl,
                now);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        await queue.RequestAsync(command.CardId, cancellationToken);
        return Result.Success();
    }
}
