using BuildingBlocks.Application;
using BuildingBlocks.SharedKernel;
using FluentValidation;
using Store.Application.Abstractions;
using Store.Domain.Shops;

namespace Store.Application.UseCases.Shops.ListShops;

/// <summary>Lista lojas com filtros opcionais por UF, cidade e trecho do nome, em páginas.</summary>
public sealed record ListShopsQuery(string? State, string? City, string? Name, int Page = 1, int PageSize = 20)
    : IQuery<PagedResult<ShopResponse>>;

public sealed class ListShopsValidator : AbstractValidator<ListShopsQuery>
{
    public ListShopsValidator()
    {
        RuleFor(q => q.Page).InclusiveBetween(1, PagedResult<ShopResponse>.MaxPage);
        RuleFor(q => q.PageSize).InclusiveBetween(1, PagedResult<ShopResponse>.MaxPageSize);
        RuleFor(q => q.State)
            .Must(state => BrazilianStates.TryNormalize(state, out _))
            .When(q => !string.IsNullOrWhiteSpace(q.State))
            .WithMessage(ShopErrors.InvalidState.Message);
        RuleFor(q => q.City).MaximumLength(Shop.MaxCityLength);
        RuleFor(q => q.Name).MaximumLength(Shop.MaxNameLength);
    }
}

public sealed class ListShopsHandler(IShopReadService reads) : IQueryHandler<ListShopsQuery, PagedResult<ShopResponse>>
{
    public async Task<Result<PagedResult<ShopResponse>>> Handle(ListShopsQuery query, CancellationToken cancellationToken)
    {
        string? state = null;
        if (!string.IsNullOrWhiteSpace(query.State))
        {
            if (!BrazilianStates.TryNormalize(query.State, out var normalized))
            {
                return ShopErrors.InvalidState;
            }

            state = normalized;
        }

        var filter = new ShopFilter(state, Blank(query.City), Blank(query.Name), query.Page, query.PageSize);
        return await reads.ListAsync(filter, cancellationToken);
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
