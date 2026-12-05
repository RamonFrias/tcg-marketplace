using System.Text.Json.Nodes;
using Search.Application.UseCases.SearchCards;

namespace Search.Infrastructure.OpenSearch;

/// <summary>
/// Monta o corpo do <c>POST /cards/_search</c> (query DSL do OpenSearch) a partir dos critérios já validados.
/// - texto: nome e coleção juntos (campo searchText), sem acento, tolerando erro de digitação e casando prefixo
///   ("chari"); casar no nome pesa mais na relevância;
/// - filtros do card: termos exatos (game, setCode, rarity, inStock);
/// - filtros de oferta: um <c>nested</c> em offers, para condição, idioma, foil e preço valerem para a mesma oferta.
///   O inner_hits traz a oferta mais barata que casou, que vira o "a partir de" do resultado.
/// </summary>
public static class CardSearchRequest
{
    private static readonly string[] SourceFields =
    [
        "cardId", "name", "game", "setCode", "setName", "collectorNumber", "rarity", "imageUrl",
        "minPrice", "shopCount", "offerCount", "conditions", "languages", "hasFoil",
    ];

    public static JsonObject Build(CardSearchCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(criteria);

        var filters = new JsonArray();
        AddTerm(filters, "game", criteria.Game);
        AddTerm(filters, "setCode", criteria.SetCode);
        AddTerm(filters, "rarity", criteria.Rarity);
        if (criteria.InStockOnly)
        {
            filters.Add(Term("inStock", true));
        }

        if (criteria.HasOfferFilter)
        {
            filters.Add(new JsonObject
            {
                ["nested"] = new JsonObject
                {
                    ["path"] = "offers",
                    ["query"] = OfferFilter(criteria),
                    ["inner_hits"] = new JsonObject
                    {
                        ["size"] = 1,
                        ["sort"] = new JsonArray(new JsonObject { ["offers.price"] = new JsonObject { ["order"] = "asc" } }),
                    },
                },
            });
        }

        var boolQuery = new JsonObject();
        if (criteria.Text is not null)
        {
            boolQuery["must"] = new JsonArray(TextQuery(criteria.Text));

            // Não muda o que casa (o must já decide), só a ordem: card cujo nome casa vem antes do que casa pela coleção.
            boolQuery["should"] = new JsonArray(new JsonObject
            {
                ["match"] = new JsonObject { ["name"] = new JsonObject { ["query"] = criteria.Text, ["boost"] = 3 } },
            });
        }

        boolQuery["filter"] = filters;

        return new JsonObject
        {
            ["from"] = (criteria.Page - 1) * criteria.PageSize,
            ["size"] = criteria.PageSize,
            ["track_total_hits"] = true,
            ["_source"] = new JsonArray(SourceFields.Select(field => (JsonNode)JsonValue.Create(field)).ToArray()),
            ["query"] = new JsonObject { ["bool"] = boolQuery },
            ["sort"] = Sort(criteria),
        };
    }

    private static JsonObject TextQuery(string text) => new()
    {
        ["bool"] = new JsonObject
        {
            ["should"] = new JsonArray(
                // Todas as palavras, no nome ou na coleção, com 1 ou 2 letras erradas conforme o tamanho (AUTO).
                new JsonObject
                {
                    ["match"] = new JsonObject
                    {
                        [CardIndexDefinition.SearchTextField] = new JsonObject
                        {
                            ["query"] = text,
                            ["fuzziness"] = "AUTO",
                            ["operator"] = "and",
                        },
                    },
                },
                // A última palavra como prefixo, para a busca enquanto digita ("charizard obs").
                new JsonObject
                {
                    ["match_bool_prefix"] = new JsonObject
                    {
                        [CardIndexDefinition.SearchTextField] = new JsonObject { ["query"] = text, ["operator"] = "and" },
                    },
                },
                // Sigla exata da coleção ("OBF").
                new JsonObject { ["term"] = new JsonObject { ["setCode"] = new JsonObject { ["value"] = text, ["boost"] = 2 } } }),
            ["minimum_should_match"] = 1,
        },
    };

    private static JsonObject OfferFilter(CardSearchCriteria criteria)
    {
        var filters = new JsonArray();
        AddTerm(filters, "offers.condition", criteria.Condition);
        AddTerm(filters, "offers.language", criteria.Language);
        if (criteria.Foil is { } foil)
        {
            filters.Add(Term("offers.isFoil", foil));
        }

        if (criteria.MinPrice is not null || criteria.MaxPrice is not null)
        {
            var range = new JsonObject();
            if (criteria.MinPrice is { } min)
            {
                range["gte"] = min;
            }

            if (criteria.MaxPrice is { } max)
            {
                range["lte"] = max;
            }

            filters.Add(new JsonObject { ["range"] = new JsonObject { ["offers.price"] = range } });
        }

        return new JsonObject { ["bool"] = new JsonObject { ["filter"] = filters } };
    }

    private static JsonArray Sort(CardSearchCriteria criteria)
    {
        var sort = new JsonArray();
        switch (criteria.Sort)
        {
            case CardSearchSort.PriceAsc or CardSearchSort.PriceDesc:
                var order = criteria.Sort == CardSearchSort.PriceAsc ? "asc" : "desc";
                sort.Add(criteria.HasOfferFilter
                    // Ordena pela oferta mais barata entre as que casam (não pela mais barata do card).
                    ? new JsonObject
                    {
                        ["offers.price"] = new JsonObject
                        {
                            ["order"] = order,
                            ["mode"] = "min",
                            ["nested"] = new JsonObject { ["path"] = "offers", ["filter"] = OfferFilter(criteria) },
                            ["missing"] = "_last",
                        },
                    }
                    : new JsonObject { ["minPrice"] = new JsonObject { ["order"] = order, ["missing"] = "_last" } });
                sort.Add(Asc("name.sort"));
                break;
            case CardSearchSort.Relevance when criteria.Text is not null:
                sort.Add("_score");
                sort.Add(Asc("name.sort"));
                break;
            default:
                // Sem texto não há relevância: ordem alfabética.
                sort.Add(Asc("name.sort"));
                break;
        }

        // Desempate pelo id: sem ele, cards empatados podem trocar de página entre uma consulta e outra.
        sort.Add(Asc("cardId"));
        return sort;
    }

    private static JsonObject Asc(string field) => new() { [field] = new JsonObject { ["order"] = "asc" } };

    private static void AddTerm(JsonArray filters, string field, string? value)
    {
        if (value is not null)
        {
            filters.Add(Term(field, value));
        }
    }

    private static JsonObject Term(string field, JsonNode value) =>
        new() { ["term"] = new JsonObject { [field] = value } };
}
