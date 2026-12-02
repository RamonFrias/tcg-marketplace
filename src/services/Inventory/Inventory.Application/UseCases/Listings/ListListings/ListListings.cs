using BuildingBlocks.Application;
using BuildingBlocks.SharedKernel;
using FluentValidation;
using Inventory.Application.Abstractions;
using Inventory.Domain.Listings;

namespace Inventory.Application.UseCases.Listings.ListListings;

/// <summary>
/// Lista ofertas do mais barato para o mais caro, com filtros opcionais: card, loja, condição, idioma, foil e
/// só com estoque. É a consulta de "quem vende este card e por quanto".
/// </summary>
public sealed record ListListingsQuery(
    Guid? CardId,
    Guid? ShopId,
    string? Condition,
    string? Language,
    bool? Foil,
    bool InStockOnly = false,
    int Page = 1,
    int PageSize = 20) : IQuery<PagedResult<ListingResponse>>;

public sealed class ListListingsValidator : AbstractValidator<ListListingsQuery>
{
    public ListListingsValidator()
    {
        RuleFor(q => q.Page).InclusiveBetween(1, PagedResult<ListingResponse>.MaxPage);
        RuleFor(q => q.PageSize).InclusiveBetween(1, PagedResult<ListingResponse>.MaxPageSize);
        RuleFor(q => q.Condition)
            .Must(condition => CardConditions.TryParse(condition, out _))
            .When(q => !string.IsNullOrWhiteSpace(q.Condition))
            .WithMessage(ListingErrors.InvalidCondition.Message);
        RuleFor(q => q.Language)
            .Must(language => CardLanguages.TryNormalize(language, out _))
            .When(q => !string.IsNullOrWhiteSpace(q.Language))
            .WithMessage(ListingErrors.InvalidLanguage.Message);
    }
}

public sealed class ListListingsHandler(IListingReadService reads)
    : IQueryHandler<ListListingsQuery, PagedResult<ListingResponse>>
{
    public async Task<Result<PagedResult<ListingResponse>>> Handle(ListListingsQuery query, CancellationToken cancellationToken)
    {
        CardCondition? condition = null;
        if (!string.IsNullOrWhiteSpace(query.Condition))
        {
            if (!CardConditions.TryParse(query.Condition, out var parsed))
            {
                return ListingErrors.InvalidCondition;
            }

            condition = parsed;
        }

        string? language = null;
        if (!string.IsNullOrWhiteSpace(query.Language))
        {
            if (!CardLanguages.TryNormalize(query.Language, out var normalized))
            {
                return ListingErrors.InvalidLanguage;
            }

            language = normalized;
        }

        var filter = new ListingFilter(
            query.CardId,
            query.ShopId,
            condition,
            language,
            query.Foil,
            query.InStockOnly,
            query.Page,
            query.PageSize);
        return await reads.ListAsync(filter, cancellationToken);
    }
}
