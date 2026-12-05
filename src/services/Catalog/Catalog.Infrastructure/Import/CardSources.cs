using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Catalog.Application.Abstractions;
using Catalog.Domain.Cards;

namespace Catalog.Infrastructure.Import;

/// <summary>
/// Scryfall (Magic). Termos de uso: User-Agent e Accept obrigatórios, de 50 a 100 ms entre requisições, imagens sem
/// alteração e sem cobrar pelo acesso aos dados. A resiliência padrão do ServiceDefaults repete 429 e 5xx.
/// </summary>
internal sealed class ScryfallCardSource(HttpClient http, TimeProvider clock) : ICardSource
{
    public static readonly Uri BaseAddress = new("https://api.scryfall.com/");

    public static readonly TimeSpan DelayBetweenPages = TimeSpan.FromMilliseconds(100);

    public Game Game => Game.Magic;

    public async IAsyncEnumerable<ImportedCard> GetSetAsync(string setCode, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Uri? next = new(
            $"cards/search?q={Uri.EscapeDataString($"set:{setCode}")}&unique=prints&order=set&include_extras=true",
            UriKind.Relative);
        var first = true;

        while (next is not null)
        {
            if (!first)
            {
                await Task.Delay(DelayBetweenPages, clock, cancellationToken);
            }

            var isFirstPage = first;
            first = false;
            using var response = await http.GetAsync(next, cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound && isFirstPage)
            {
                // A Scryfall responde 404 quando a busca não acha nada: coleção inexistente. Em página seguinte é erro da fonte.
                throw new CardSourceException($"A Scryfall não tem cards na coleção '{setCode}'.");
            }

            await CardSourceResponses.EnsureSuccessAsync(response, "Scryfall", cancellationToken);
            await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var json = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken);
            var page = ScryfallParser.ParsePage(json.RootElement);
            foreach (var card in page.Cards)
            {
                yield return card;
            }

            next = page.NextPage;
        }
    }
}

/// <summary>
/// pokemontcg.io (Pokémon). A chave (header X-Api-Key) é opcional e só aumenta o limite; vem da configuração
/// Catalog:PokemonTcgApiKey (user-secrets ou variável de ambiente), nunca do repositório.
/// </summary>
internal sealed class PokemonTcgCardSource(HttpClient http) : ICardSource
{
    public const int PageSize = 250;

    public static readonly Uri BaseAddress = new("https://api.pokemontcg.io/v2/");

    public Game Game => Game.Pokemon;

    public async IAsyncEnumerable<ImportedCard> GetSetAsync(string setCode, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var query = Uri.EscapeDataString($"set.id:{setCode}");
        var any = false;

        for (var page = 1; ; page++)
        {
            using var response = await http.GetAsync(
                new Uri($"cards?q={query}&page={page}&pageSize={PageSize}&orderBy=number", UriKind.Relative),
                cancellationToken);
            await CardSourceResponses.EnsureSuccessAsync(response, "pokemontcg.io", cancellationToken);
            await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var json = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken);
            var result = PokemonTcgParser.ParsePage(json.RootElement, page, PageSize);
            foreach (var card in result.Cards)
            {
                any = true;
                yield return card;
            }

            if (!result.HasMore)
            {
                break;
            }
        }

        if (!any)
        {
            throw new CardSourceException($"A pokemontcg.io não tem cards na coleção '{setCode}'.");
        }
    }
}

internal static class CardSourceResponses
{
    /// <summary>4xx que sobrou depois da resiliência vira falha da importação com o status e o começo do corpo.</summary>
    public static async Task EnsureSuccessAsync(HttpResponseMessage response, string source, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var excerpt = body.Length <= 200 ? body : body[..200];
        throw new CardSourceException($"{source} respondeu {(int)response.StatusCode}: {excerpt}");
    }
}
