using BuildingBlocks.Application;
using Search.Application.UseCases.SearchCards;
using Search.Domain.Cards;
using Search.Domain.Documents;
using Search.Domain.Offers;

namespace Search.Application.Abstractions;

/// <summary>Cópias locais de cards e ofertas no banco do Search (a fonte para montar os documentos).</summary>
public interface ISearchStore
{
    Task<CatalogCard?> FindCardAsync(Guid cardId, CancellationToken cancellationToken);

    void AddCard(CatalogCard card);

    Task<Offer?> FindOfferAsync(Guid listingId, CancellationToken cancellationToken);

    void AddOffer(Offer offer);

    Task<IReadOnlyList<CatalogCard>> GetCardsAsync(IReadOnlyCollection<Guid> cardIds, CancellationToken cancellationToken);

    Task<IReadOnlyList<Offer>> GetOffersAsync(IReadOnlyCollection<Guid> cardIds, CancellationToken cancellationToken);
}

/// <summary>
/// Fila de cards cujo documento precisa ser refeito. Os consumidores só pedem; um timer refaz em lote.
/// Assim o índice é sempre montado a partir do estado gravado, e dois eventos do mesmo card nunca escrevem
/// no OpenSearch fora de ordem.
/// </summary>
public interface IReindexQueue
{
    /// <summary>Pede a reindexação do card. Idempotente: pedir de novo atualiza o horário e zera as tentativas.</summary>
    Task RequestAsync(Guid cardId, CancellationToken cancellationToken);

    /// <summary>Pede a reindexação de todos os cards conhecidos (índice novo ou vazio).</summary>
    Task RequestAllAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Trava até <paramref name="maxCards"/> pedidos liberados, chama <paramref name="index"/> com os ids, apaga os que
    /// deram certo e adia os recusados com espera crescente (um documento ruim não trava a fila). Se o trabalho lançar
    /// exceção (OpenSearch fora), adia o lote inteiro e relança. Devolve quantos pedidos travou.
    /// </summary>
    Task<int> ProcessAsync(int maxCards, ReindexWork index, CancellationToken cancellationToken);
}

/// <summary>O índice de busca (OpenSearch).</summary>
public interface ICardIndex
{
    /// <summary>
    /// Grava ou substitui os documentos (o id do documento é o id do card). Devolve os cards que o índice recusou,
    /// com o motivo; vazio se todos entraram.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, string>> IndexAsync(IReadOnlyCollection<CardDocument> documents, CancellationToken cancellationToken);

    Task<PagedResult<CardSearchHit>> SearchAsync(CardSearchCriteria criteria, CancellationToken cancellationToken);
}

/// <summary>O trabalho de um lote da fila: recebe os cards travados e devolve os que falharam, com o motivo.</summary>
public delegate Task<IReadOnlyDictionary<Guid, string>> ReindexWork(IReadOnlyList<Guid> cardIds, CancellationToken cancellationToken);
