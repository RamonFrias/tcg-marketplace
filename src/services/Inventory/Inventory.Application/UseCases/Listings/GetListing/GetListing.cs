using BuildingBlocks.Application;
using BuildingBlocks.SharedKernel;
using Inventory.Application.Abstractions;
using Inventory.Domain.Listings;

namespace Inventory.Application.UseCases.Listings.GetListing;

public sealed record GetListingQuery(Guid Id) : IQuery<ListingResponse>;

public sealed class GetListingHandler(IListingReadService reads) : IQueryHandler<GetListingQuery, ListingResponse>
{
    public async Task<Result<ListingResponse>> Handle(GetListingQuery query, CancellationToken cancellationToken)
    {
        var listing = await reads.GetByIdAsync(query.Id, cancellationToken);
        return listing is null ? ListingErrors.NotFound : listing;
    }
}
