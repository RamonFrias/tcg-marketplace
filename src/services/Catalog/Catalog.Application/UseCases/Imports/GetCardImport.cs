using BuildingBlocks.Application;
using BuildingBlocks.SharedKernel;
using Catalog.Application.Abstractions;
using Catalog.Domain.Imports;

namespace Catalog.Application.UseCases.Imports;

public sealed record GetCardImportQuery(Guid Id) : IQuery<CardImportResponse>;

public sealed record CardImportResponse(
    Guid Id,
    string Game,
    string SetCode,
    string Status,
    int Imported,
    int Skipped,
    int Invalid,
    string? Error,
    DateTimeOffset RequestedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt)
{
    public static CardImportResponse From(CardImport cardImport)
    {
        ArgumentNullException.ThrowIfNull(cardImport);
        return new(
            cardImport.Id.Value,
            cardImport.Game.ToString(),
            cardImport.SetCode,
            cardImport.Status.ToString(),
            cardImport.Imported,
            cardImport.Skipped,
            cardImport.Invalid,
            cardImport.Error,
            cardImport.RequestedAt,
            cardImport.StartedAt,
            cardImport.FinishedAt);
    }
}

public sealed class GetCardImportHandler(ICardImportRepository imports) : IQueryHandler<GetCardImportQuery, CardImportResponse>
{
    public async Task<Result<CardImportResponse>> Handle(GetCardImportQuery query, CancellationToken cancellationToken)
    {
        var cardImport = await imports.FindAsync(new CardImportId(query.Id), cancellationToken);
        return cardImport is null ? CardImportErrors.NotFound : CardImportResponse.From(cardImport);
    }
}
