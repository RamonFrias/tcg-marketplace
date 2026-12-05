using System.Text.Json;

namespace BuildingBlocks.Contracts;

/// <summary>
/// Formato do evento na mensagem: JSON com nomes em camelCase. Quem publica (Outbox) e quem consome
/// (Function com ServiceBusTrigger) usam estas mesmas opções.
/// </summary>
public static class IntegrationEventJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Serialize(IIntegrationEvent integrationEvent)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return JsonSerializer.Serialize(integrationEvent, integrationEvent.GetType(), Options);
    }

    /// <summary>Lê o evento. Devolve null se o corpo não for um JSON válido do contrato (a mensagem vai para a dead-letter).</summary>
    public static TEvent? Deserialize<TEvent>(string json)
        where TEvent : class, IIntegrationEvent
    {
        try
        {
            var integrationEvent = JsonSerializer.Deserialize<TEvent>(json, Options);
            return integrationEvent is { EventId: var id } && id != Guid.Empty ? integrationEvent : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
