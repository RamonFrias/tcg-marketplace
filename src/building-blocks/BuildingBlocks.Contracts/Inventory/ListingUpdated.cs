namespace BuildingBlocks.Contracts.Inventory;

/// <summary>
/// Uma oferta foi criada ou alterada. Leva o estado inteiro da oferta (não só o que mudou) e a <see cref="Revision"/>,
/// que cresce a cada alteração: o consumidor guarda a maior que viu e ignora evento velho que chegue fora de ordem.
/// O Search usa para montar o resumo de ofertas de cada card.
/// </summary>
/// <param name="Condition">Sigla da condição: NM, LP, MP, HP ou DMG.</param>
/// <param name="Language">Sigla do idioma em maiúsculas (PT, EN, JA...).</param>
/// <param name="Quantity">Unidades disponíveis. Zero = esgotada.</param>
public sealed record ListingUpdated(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ListingId,
    Guid ShopId,
    Guid CardId,
    string Condition,
    string Language,
    bool IsFoil,
    string? Edition,
    decimal Price,
    string Currency,
    int Quantity,
    int Revision) : IIntegrationEvent;
