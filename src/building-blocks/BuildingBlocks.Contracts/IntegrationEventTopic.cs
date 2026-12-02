using System.Text;

namespace BuildingBlocks.Contracts;

/// <summary>
/// Nome do tópico no Service Bus de cada evento de integração: o nome do tipo em kebab-case
/// (<c>ShopRegistered</c> → <c>shop-registered</c>, <c>StockReservedV2</c> → <c>stock-reserved-v2</c>).
/// Quem publica e o AppHost usam a mesma regra, então o tópico nunca diverge do contrato.
/// </summary>
public static class IntegrationEventTopic
{
    public static string For<TEvent>()
        where TEvent : IIntegrationEvent => For(typeof(TEvent));

    public static string For(Type eventType)
    {
        ArgumentNullException.ThrowIfNull(eventType);
        if (!typeof(IIntegrationEvent).IsAssignableFrom(eventType))
        {
            throw new ArgumentException($"{eventType.Name} não é um evento de integração.", nameof(eventType));
        }

        var name = eventType.Name;
        var topic = new StringBuilder(name.Length + 8);
        for (var i = 0; i < name.Length; i++)
        {
            var current = name[i];
            // Só a maiúscula abre palavra; o número da versão fica colado no "v" (V2 → v2).
            if (i > 0 && char.IsUpper(current))
            {
                topic.Append('-');
            }

            topic.Append(char.ToLowerInvariant(current));
        }

        return topic.ToString();
    }
}
