using Catalog.Domain.Cards;
using CardRegistered = BuildingBlocks.Contracts.Catalog.CardRegistered;

namespace Catalog.Application.IntegrationEvents;

/// <summary>
/// Traduz o card para o contrato público. O evento de integração leva só o que os outros serviços usam,
/// com tipos simples (o jogo vai como texto), e não muda quando o domínio do Catalog mudar.
/// </summary>
public static class CardIntegrationEvents
{
    public static CardRegistered Registered(Card card, DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(card);

        return new CardRegistered(
            Guid.CreateVersion7(occurredAt),
            occurredAt,
            card.Id.Value,
            card.Game.ToString(),
            card.SetCode,
            card.SetName,
            card.CollectorNumber,
            card.Name,
            card.Rarity,
            card.ImageUrl);
    }
}
