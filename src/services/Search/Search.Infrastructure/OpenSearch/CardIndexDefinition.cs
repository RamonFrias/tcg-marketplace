using System.Text.Json.Nodes;

namespace Search.Infrastructure.OpenSearch;

/// <summary>
/// O índice de cards. A aplicação sempre usa o alias <see cref="Alias"/>; o índice físico leva a versão do mapeamento.
/// Mudou o mapeamento? Sobe a versão: ao subir, o Search cria o índice novo, passa o alias para ele e, como está vazio,
/// pede a reindexação de tudo a partir do banco (ADR 0011). O índice antigo fica para ser apagado à mão.
/// </summary>
public static class CardIndexDefinition
{
    public const string Alias = "cards";

    // v2: campo search_text (nome + coleção) para o texto casar as duas coisas juntas.
    public const string IndexName = "cards-v2";

    /// <summary>Nome e coleção copiados para um campo só (copy_to): "charizard obsidian" casa os dois.</summary>
    public const string SearchTextField = "searchText";

    public static JsonObject Body() => new()
    {
        ["settings"] = new JsonObject
        {
            // Um nó só no ambiente local: sem réplica, senão o índice fica amarelo para sempre.
            ["number_of_shards"] = 1,
            ["number_of_replicas"] = 0,
            ["analysis"] = new JsonObject
            {
                // "Pokémon" e "pokemon" viram o mesmo termo.
                ["analyzer"] = new JsonObject
                {
                    ["folded"] = new JsonObject
                    {
                        ["tokenizer"] = "standard",
                        ["filter"] = new JsonArray("lowercase", "asciifolding"),
                    },
                },
                ["normalizer"] = new JsonObject
                {
                    ["folded"] = new JsonObject
                    {
                        ["type"] = "custom",
                        ["filter"] = new JsonArray("lowercase", "asciifolding"),
                    },
                },
            },
        },
        ["mappings"] = new JsonObject
        {
            // Campo que não está aqui é recusado: o documento é montado pelo próprio serviço.
            ["dynamic"] = "strict",
            ["properties"] = new JsonObject
            {
                ["cardId"] = Keyword(),
                ["name"] = new JsonObject
                {
                    ["type"] = "text",
                    ["analyzer"] = "folded",
                    ["fields"] = new JsonObject { ["sort"] = Keyword(normalized: true) },
                    ["copy_to"] = SearchTextField,
                },
                [SearchTextField] = new JsonObject { ["type"] = "text", ["analyzer"] = "folded" },
                ["game"] = Keyword(normalized: true),
                ["setCode"] = Keyword(normalized: true),
                ["setName"] = new JsonObject { ["type"] = "text", ["analyzer"] = "folded", ["copy_to"] = SearchTextField },
                ["collectorNumber"] = Keyword(),
                ["rarity"] = Keyword(normalized: true),
                ["imageUrl"] = new JsonObject { ["type"] = "keyword", ["index"] = false },
                ["minPrice"] = Price(),
                ["shopCount"] = Integer(),
                ["offerCount"] = Integer(),
                ["totalQuantity"] = Integer(),
                ["conditions"] = Keyword(),
                ["languages"] = Keyword(),
                ["hasFoil"] = Boolean(),
                ["inStock"] = Boolean(),
                ["updatedAt"] = new JsonObject { ["type"] = "date" },
                ["offers"] = new JsonObject
                {
                    ["type"] = "nested",
                    ["properties"] = new JsonObject
                    {
                        ["listingId"] = Keyword(),
                        ["shopId"] = Keyword(),
                        ["condition"] = Keyword(),
                        ["language"] = Keyword(),
                        ["isFoil"] = Boolean(),
                        ["price"] = Price(),
                        ["quantity"] = Integer(),
                    },
                },
            },
        },
    };

    private static JsonObject Keyword(bool normalized = false)
    {
        var field = new JsonObject { ["type"] = "keyword" };
        if (normalized)
        {
            field["normalizer"] = "folded";
        }

        return field;
    }

    // Centavos exatos: guarda o valor × 100 como inteiro.
    private static JsonObject Price() => new() { ["type"] = "scaled_float", ["scaling_factor"] = 100 };

    private static JsonObject Integer() => new() { ["type"] = "integer" };

    private static JsonObject Boolean() => new() { ["type"] = "boolean" };
}
