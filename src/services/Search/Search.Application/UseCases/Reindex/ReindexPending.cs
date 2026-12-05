using BuildingBlocks.Application;
using BuildingBlocks.SharedKernel;
using Search.Application.Abstractions;
using Search.Domain.Documents;

namespace Search.Application.UseCases.Reindex;

/// <summary>Refaz os documentos dos cards pedidos na fila. Chamado pelo timer; devolve quantos pedidos tratou.</summary>
public sealed record ReindexPendingCommand(int MaxCards = ReindexPendingCommand.DefaultBatch) : ICommand<int>
{
    /// <summary>Lote pequeno: os pedidos ficam travados enquanto o _bulk roda, e os consumidores esperam por eles.</summary>
    public const int DefaultBatch = 50;
}

public sealed class ReindexPendingHandler(
    IReindexQueue queue,
    ISearchStore store,
    ICardIndex index,
    TimeProvider clock) : ICommandHandler<ReindexPendingCommand, int>
{
    public async Task<Result<int>> Handle(ReindexPendingCommand command, CancellationToken cancellationToken)
    {
        var processed = await queue.ProcessAsync(command.MaxCards, IndexAsync, cancellationToken);
        return processed;
    }

    private async Task<IReadOnlyDictionary<Guid, string>> IndexAsync(IReadOnlyList<Guid> cardIds, CancellationToken cancellationToken)
    {
        var cards = await store.GetCardsAsync(cardIds, cancellationToken);
        var offers = await store.GetOffersAsync(cardIds, cancellationToken);
        var offersByCard = offers.ToLookup(offer => offer.CardId);
        var now = clock.GetUtcNow();

        // Card ainda desconhecido (a oferta chegou antes do CardRegistered) fica de fora: o evento do card pede de novo.
        var documents = cards.Select(card => CardDocument.Build(card, offersByCard[card.CardId], now)).ToList();
        return documents.Count > 0
            ? await index.IndexAsync(documents, cancellationToken)
            : new Dictionary<Guid, string>();
    }
}
