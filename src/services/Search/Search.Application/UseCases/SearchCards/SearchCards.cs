using BuildingBlocks.Application;
using BuildingBlocks.SharedKernel;
using FluentValidation;
using Search.Application.Abstractions;
using Search.Domain;
using Search.Domain.Documents;

namespace Search.Application.UseCases.SearchCards;

/// <summary>
/// Busca de cards: texto livre (nome e coleção, sem acento e com tolerância a erro de digitação), filtros do card
/// (jogo, coleção, raridade) e filtros de oferta (condição, idioma, foil, faixa de preço), que valem para a mesma
/// oferta. Cada resultado é um card com o menor preço entre as ofertas que casam.
/// </summary>
public sealed record SearchCardsQuery(
    string? Q = null,
    string? Game = null,
    string? Set = null,
    string? Rarity = null,
    string? Condition = null,
    string? Language = null,
    bool? Foil = null,
    bool InStockOnly = false,
    decimal? MinPrice = null,
    decimal? MaxPrice = null,
    string? Sort = null,
    int Page = 1,
    int PageSize = 20) : IQuery<PagedResult<CardSearchHit>>
{
    public const int MaxTextLength = 100;

    /// <summary>O OpenSearch só pagina até essa posição (index.max_result_window, padrão 10.000).</summary>
    public const int MaxResultWindow = 10_000;
}

public enum CardSearchSort
{
    Relevance,
    PriceAsc,
    PriceDesc,
    Name,
}

public static class CardSearchSorts
{
    public static bool TryParse(string? value, out CardSearchSort sort)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case null or "" or "relevance":
                sort = CardSearchSort.Relevance;
                return true;
            case "price":
                sort = CardSearchSort.PriceAsc;
                return true;
            case "-price":
                sort = CardSearchSort.PriceDesc;
                return true;
            case "name":
                sort = CardSearchSort.Name;
                return true;
            default:
                sort = default;
                return false;
        }
    }
}

/// <summary>A busca já normalizada, como o índice recebe.</summary>
public sealed record CardSearchCriteria(
    string? Text,
    string? Game,
    string? SetCode,
    string? Rarity,
    string? Condition,
    string? Language,
    bool? Foil,
    bool InStockOnly,
    decimal? MinPrice,
    decimal? MaxPrice,
    CardSearchSort Sort,
    int Page,
    int PageSize)
{
    /// <summary>Algum filtro que precisa casar com uma oferta específica (e não com o card).</summary>
    public bool HasOfferFilter =>
        Condition is not null || Language is not null || Foil is not null || MinPrice is not null || MaxPrice is not null;
}

/// <summary>Um card no resultado. <see cref="FromPrice"/> é o menor preço entre as ofertas que casam com os filtros.</summary>
public sealed record CardSearchHit(
    Guid CardId,
    string Name,
    string Game,
    string SetCode,
    string SetName,
    string CollectorNumber,
    string Rarity,
    string? ImageUrl,
    decimal? FromPrice,
    int ShopCount,
    int OfferCount,
    IReadOnlyList<string> Conditions,
    IReadOnlyList<string> Languages,
    bool HasFoil);

public sealed class SearchCardsValidator : AbstractValidator<SearchCardsQuery>
{
    public SearchCardsValidator()
    {
        RuleFor(q => q.Page).GreaterThanOrEqualTo(1);
        RuleFor(q => q.PageSize).InclusiveBetween(1, PagedResult<CardSearchHit>.MaxPageSize);
        RuleFor(q => q)
            .Must(q => (long)q.Page * q.PageSize <= SearchCardsQuery.MaxResultWindow)
            .When(q => q.Page >= 1 && q.PageSize >= 1)
            .WithName("Page")
            .WithMessage($"A busca só pagina até o resultado {SearchCardsQuery.MaxResultWindow:N0}; refine os filtros.");
        RuleFor(q => q.Q).MaximumLength(SearchCardsQuery.MaxTextLength);
        RuleFor(q => q.Condition)
            .Must(condition => CardDocument.ConditionOrder.Contains(condition!.Trim().ToUpperInvariant()))
            .When(q => !string.IsNullOrWhiteSpace(q.Condition))
            .WithMessage($"Condição desconhecida. Use {string.Join(", ", CardDocument.ConditionOrder)}.");
        RuleFor(q => q.Language)
            .Must(language => language!.Trim().Length == 2 && language.Trim().All(char.IsAsciiLetter))
            .When(q => !string.IsNullOrWhiteSpace(q.Language))
            .WithMessage("Idioma é a sigla de duas letras (PT, EN, JA...).");
        RuleFor(q => q.MinPrice).GreaterThanOrEqualTo(0m);
        RuleFor(q => q.MaxPrice).GreaterThanOrEqualTo(0m);
        RuleFor(q => q)
            .Must(q => q.MinPrice <= q.MaxPrice)
            .When(q => q.MinPrice is not null && q.MaxPrice is not null)
            .WithName("MinPrice")
            .WithMessage(SearchErrors.InvalidPriceRange.Message);
        RuleFor(q => q.Sort)
            .Must(sort => CardSearchSorts.TryParse(sort, out _))
            .WithMessage(SearchErrors.InvalidSort.Message);
    }
}

public sealed class SearchCardsHandler(ICardIndex index) : IQueryHandler<SearchCardsQuery, PagedResult<CardSearchHit>>
{
    public async Task<Result<PagedResult<CardSearchHit>>> Handle(SearchCardsQuery query, CancellationToken cancellationToken)
    {
        if (!CardSearchSorts.TryParse(query.Sort, out var sort))
        {
            return SearchErrors.InvalidSort;
        }

        var criteria = new CardSearchCriteria(
            Clean(query.Q),
            Clean(query.Game),
            Clean(query.Set),
            Clean(query.Rarity),
            Clean(query.Condition)?.ToUpperInvariant(),
            Clean(query.Language)?.ToUpperInvariant(),
            query.Foil,
            query.InStockOnly,
            query.MinPrice,
            query.MaxPrice,
            sort,
            query.Page,
            query.PageSize);
        return await index.SearchAsync(criteria, cancellationToken);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
