using Catalog.Domain.Cards;

namespace Catalog.Application.Abstractions;

/// <summary>Escrita de cards (agregado). A leitura para a API fica em <see cref="ICardReadService"/>.</summary>
public interface ICardRepository
{
    Task<bool> ExistsAsync(Game game, string setCode, string collectorNumber, CancellationToken cancellationToken);

    /// <summary>Números dos cards já cadastrados numa coleção (a importação pula estes).</summary>
    Task<IReadOnlySet<string>> GetCollectorNumbersAsync(Game game, string setCode, CancellationToken cancellationToken);

    void Add(Card card);
}
