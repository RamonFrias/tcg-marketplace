using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Application;
using Search.Application.Abstractions;
using Search.Application.UseCases.SearchCards;
using Search.Domain.Documents;

namespace Search.Infrastructure.OpenSearch;

/// <summary>
/// Fala com o OpenSearch pela API REST (HttpClient com service discovery e resiliência do ServiceDefaults), sem SDK:
/// o corpo das chamadas é o mesmo JSON da documentação do OpenSearch.
/// </summary>
public sealed class OpenSearchCardIndex(HttpClient http) : ICardIndex
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyDictionary<Guid, string>> IndexAsync(IReadOnlyCollection<CardDocument> documents, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(documents);
        if (documents.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        // _bulk: uma linha de ação e uma de documento por card (NDJSON). index com o mesmo _id substitui o documento.
        var body = new StringBuilder();
        foreach (var document in documents)
        {
            body.Append("{\"index\":{\"_index\":\"").Append(CardIndexDefinition.Alias)
                .Append("\",\"_id\":\"").Append(document.CardId).Append("\"}}\n");
            body.Append(JsonSerializer.Serialize(document, Json)).Append('\n');
        }

        using var content = new StringContent(body.ToString(), Encoding.UTF8, "application/x-ndjson");
        using var response = await http.PostAsync("_bulk", content, cancellationToken);
        response.EnsureSuccessStatusCode();

        // Item recusado não derruba o lote: volta para a fila adiar só ele.
        using var result = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        return BulkResponse.Failures(result);
    }

    public async Task<PagedResult<CardSearchHit>> SearchAsync(CardSearchCriteria criteria, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(criteria);

        var request = CardSearchRequest.Build(criteria);
        using var response = await http.PostAsJsonAsync($"{CardIndexDefinition.Alias}/_search", request, Json, cancellationToken);
        response.EnsureSuccessStatusCode();

        using var result = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        return CardSearchResponse.Parse(result, criteria.Page, criteria.PageSize);
    }

    /// <summary>
    /// Garante que o alias aponta para o índice da versão atual (<see cref="CardIndexDefinition.IndexName"/>), criando-o
    /// se preciso. Devolve true se o índice está vazio: recém-criado, ou criado numa subida que caiu antes de pedir a
    /// reindexação. Nos dois casos, quem chamou pede a reindexação de todos os cards.
    /// </summary>
    public async Task<bool> EnsureIndexAsync(CancellationToken cancellationToken)
    {
        using (var exists = await http.SendAsync(new HttpRequestMessage(HttpMethod.Head, CardIndexDefinition.IndexName), cancellationToken))
        {
            if (exists.StatusCode == HttpStatusCode.NotFound)
            {
                await CreateIndexAsync(cancellationToken);
            }
            else
            {
                exists.EnsureSuccessStatusCode();
            }
        }

        await PointAliasAsync(cancellationToken);

        using var count = await http.GetFromJsonAsync<JsonDocument>($"{CardIndexDefinition.IndexName}/_count", cancellationToken)
            ?? throw new InvalidOperationException("O OpenSearch respondeu _count vazio.");
        return count.RootElement.GetProperty("count").GetInt64() == 0;
    }

    private async Task CreateIndexAsync(CancellationToken cancellationToken)
    {
        using var created = await http.PutAsJsonAsync(CardIndexDefinition.IndexName, CardIndexDefinition.Body(), Json, cancellationToken);
        if (created.StatusCode == HttpStatusCode.BadRequest)
        {
            // Outra instância criou o índice entre o HEAD e o PUT.
            var error = await created.Content.ReadFromJsonAsync<JsonObject>(cancellationToken);
            if (error?["error"]?["type"]?.GetValue<string>() == "resource_already_exists_exception")
            {
                return;
            }
        }

        created.EnsureSuccessStatusCode();
    }

    // Tira o alias dos índices antigos e põe no atual, numa ação só (_aliases é atômico): a busca nunca fica sem índice.
    private async Task PointAliasAsync(CancellationToken cancellationToken)
    {
        var current = new List<string>();
        using (var aliases = await http.GetAsync($"_alias/{CardIndexDefinition.Alias}", cancellationToken))
        {
            if (aliases.StatusCode != HttpStatusCode.NotFound)
            {
                aliases.EnsureSuccessStatusCode();
                var body = await aliases.Content.ReadFromJsonAsync<JsonObject>(cancellationToken);
                current.AddRange(body?.Select(index => index.Key) ?? []);
            }
        }

        if (current.Count == 1 && current[0] == CardIndexDefinition.IndexName)
        {
            return;
        }

        var actions = new JsonArray();
        foreach (var old in current.Where(index => index != CardIndexDefinition.IndexName))
        {
            actions.Add(new JsonObject { ["remove"] = new JsonObject { ["index"] = old, ["alias"] = CardIndexDefinition.Alias } });
        }

        actions.Add(new JsonObject { ["add"] = new JsonObject { ["index"] = CardIndexDefinition.IndexName, ["alias"] = CardIndexDefinition.Alias } });
        using var moved = await http.PostAsJsonAsync("_aliases", new JsonObject { ["actions"] = actions }, Json, cancellationToken);
        moved.EnsureSuccessStatusCode();
    }
}
