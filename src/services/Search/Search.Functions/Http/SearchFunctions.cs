using System.Globalization;
using BuildingBlocks.Application;
using BuildingBlocks.Functions;
using BuildingBlocks.SharedKernel;
using FluentValidation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Search.Application.UseCases.SearchCards;

namespace Search.Functions.Http;

/// <summary>
/// GET /api/search/cards?q=&amp;game=&amp;set=&amp;rarity=&amp;condition=&amp;language=&amp;foil=&amp;inStock=&amp;minPrice=&amp;maxPrice=&amp;sort=&amp;page=&amp;pageSize=
/// Fina: lê a query string, valida, chama o handler e traduz o resultado.
/// </summary>
public sealed class SearchFunctions(
    IQueryHandler<SearchCardsQuery, PagedResult<CardSearchHit>> searchCards,
    IValidator<SearchCardsQuery> validator)
{
    [Function("SearchCards")]
    public async Task<IActionResult> Search(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "search/cards")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var (foil, badFoil) = ReadBool(request, "foil");
        var (inStock, badInStock) = ReadBool(request, "inStock");
        var (minPrice, badMin) = ReadDecimal(request, "minPrice");
        var (maxPrice, badMax) = ReadDecimal(request, "maxPrice");
        var badParameter = badFoil ?? badInStock ?? badMin ?? badMax;
        if (badParameter is not null)
        {
            return HttpResults.Problem(badParameter);
        }

        var query = new SearchCardsQuery(
            request.Query["q"],
            request.Query["game"],
            request.Query["set"],
            request.Query["rarity"],
            request.Query["condition"],
            request.Query["language"],
            foil,
            inStock ?? false,
            minPrice,
            maxPrice,
            request.Query["sort"],
            ReadInt(request, "page", 1),
            ReadInt(request, "pageSize", 20));

        var validation = await validator.ValidateAsync(query, cancellationToken);
        if (!validation.IsValid)
        {
            return HttpResults.Validation(validation);
        }

        var result = await searchCards.Handle(query, cancellationToken);
        return result.IsSuccess ? new OkObjectResult(result.Value) : HttpResults.Problem(result.Error);
    }

    // Ausente usa o padrão; valor não numérico vira 0 e o validador devolve 400 apontando o campo.
    private static int ReadInt(HttpRequest request, string name, int fallback)
    {
        var raw = request.Query[name].ToString();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;
    }

    private static (bool? Value, Error? Error) ReadBool(HttpRequest request, string name)
    {
        var raw = request.Query[name].ToString();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return (null, null);
        }

        return bool.TryParse(raw, out var value)
            ? (value, null)
            : (null, Error.Validation($"Request.Invalid{name}", $"O parâmetro {name} aceita true ou false."));
    }

    // Preço com ponto decimal (12.50), como no JSON.
    private static (decimal? Value, Error? Error) ReadDecimal(HttpRequest request, string name)
    {
        var raw = request.Query[name].ToString();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return (null, null);
        }

        return decimal.TryParse(raw, NumberStyles.Number & ~NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var value)
            ? (value, null)
            : (null, Error.Validation($"Request.Invalid{name}", $"O parâmetro {name} é um valor em reais com ponto (ex.: 12.50)."));
    }
}
