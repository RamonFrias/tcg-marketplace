using Catalog.Domain.Cards;
using Catalog.Domain.Imports;

namespace Catalog.Application.Abstractions;

/// <summary>Card como a fonte externa devolve, já no formato do card canônico (ainda não validado).</summary>
public sealed record ImportedCard(
    string SetCode,
    string SetName,
    string CollectorNumber,
    string Name,
    string Rarity,
    string? ImageUrl);

/// <summary>Fonte externa de cards de um jogo (Scryfall para Magic, pokemontcg.io para Pokémon).</summary>
public interface ICardSource
{
    Game Game { get; }

    /// <summary>Todos os cards da coleção, página por página. Coleção inexistente lança <see cref="CardSourceException"/>.</summary>
    IAsyncEnumerable<ImportedCard> GetSetAsync(string setCode, CancellationToken cancellationToken);
}

/// <summary>Erro esperado da fonte (coleção inexistente, resposta recusada). Vira a falha da importação.</summary>
public sealed class CardSourceException(string message, Exception? innerException = null) : Exception(message, innerException);

public interface ICardImportRepository
{
    void Add(CardImport cardImport);

    Task<CardImport?> FindAsync(CardImportId id, CancellationToken cancellationToken);

    /// <summary>Pedido ainda pendente ou em andamento da mesma coleção, se houver.</summary>
    Task<CardImport?> FindActiveAsync(Game game, string setCode, CancellationToken cancellationToken);

    /// <summary>
    /// Pega a próxima importação pendente, ou uma em andamento sem sinal de vida desde antes de
    /// <paramref name="staleBefore"/> (o processo caiu), de forma atômica: duas instâncias nunca pegam a mesma.
    /// </summary>
    Task<CardImport?> ClaimNextAsync(DateTimeOffset now, DateTimeOffset staleBefore, CancellationToken cancellationToken);

    /// <summary>
    /// Grava só o estado de falha da importação, sem o resto do que está pendente na unidade de trabalho (os cards do
    /// lote que falhou, que podem ser a causa da falha).
    /// </summary>
    Task SaveFailureAsync(CardImport cardImport, CancellationToken cancellationToken);
}
