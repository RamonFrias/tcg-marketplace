using System.Text.Json;

namespace Search.Infrastructure.OpenSearch;

/// <summary>
/// Lê a resposta do <c>_bulk</c>. Ele responde 200 mesmo quando parte dos itens falhou: o detalhe vem em
/// <c>errors</c> e no <c>error</c> de cada item.
/// </summary>
public static class BulkResponse
{
    /// <summary>Os cards recusados, com "tipo: motivo" do erro. Vazio se todos entraram.</summary>
    public static IReadOnlyDictionary<Guid, string> Failures(JsonDocument response)
    {
        ArgumentNullException.ThrowIfNull(response);

        var failures = new Dictionary<Guid, string>();
        if (!response.RootElement.GetProperty("errors").GetBoolean())
        {
            return failures;
        }

        foreach (var item in response.RootElement.GetProperty("items").EnumerateArray())
        {
            var result = item.GetProperty("index");
            if (result.TryGetProperty("error", out var error) && Guid.TryParse(result.GetProperty("_id").GetString(), out var cardId))
            {
                var type = error.TryGetProperty("type", out var t) ? t.GetString() : "error";
                var reason = error.TryGetProperty("reason", out var r) ? r.GetString() : error.ToString();
                failures[cardId] = $"{type}: {reason}";
            }
        }

        return failures;
    }
}
