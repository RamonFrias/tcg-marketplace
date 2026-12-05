using BuildingBlocks.Application;
using BuildingBlocks.SharedKernel;
using Search.Application.Abstractions;
using Search.Domain;
using Search.Domain.Offers;

namespace Search.Application.UseCases.Offers;

/// <summary>Uma oferta foi criada ou alterada no Inventory (evento ListingUpdated, com o estado inteiro).</summary>
public sealed record ApplyListingUpdateCommand(
    Guid ListingId,
    Guid CardId,
    Guid ShopId,
    string Condition,
    string Language,
    bool IsFoil,
    string? Edition,
    decimal Price,
    string Currency,
    int Quantity,
    int Revision) : ICommand;

/// <summary>
/// Guarda o estado da oferta se a revisão for mais nova e pede a reindexação do card. A revisão faz o papel do Inbox:
/// evento repetido ou fora de ordem não volta o estado. Duas entregas simultâneas da mesma oferta colidem na
/// concorrência otimista (a revisão é o token) e a segunda volta para a fila do Service Bus.
/// </summary>
public sealed class ApplyListingUpdateHandler(
    ISearchStore store,
    IReindexQueue queue,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<ApplyListingUpdateCommand>
{
    public const string SupportedCurrency = "BRL";

    public async Task<Result> Handle(ApplyListingUpdateCommand command, CancellationToken cancellationToken)
    {
        if (!string.Equals(command.Currency, SupportedCurrency, StringComparison.OrdinalIgnoreCase))
        {
            return Result.Failure(SearchErrors.UnsupportedCurrency);
        }

        var incoming = Offer.Create(
            command.ListingId,
            command.CardId,
            command.ShopId,
            command.Condition,
            command.Language,
            command.IsFoil,
            command.Edition,
            command.Price,
            command.Quantity,
            command.Revision,
            clock.GetUtcNow());
        if (incoming.IsFailure)
        {
            return Result.Failure(incoming.Error);
        }

        var existing = await store.FindOfferAsync(command.ListingId, cancellationToken);
        var previousCardId = existing?.CardId;
        bool changed;
        if (existing is null)
        {
            store.AddOffer(incoming.Value);
            changed = true;
        }
        else
        {
            changed = existing.ApplyIfNewer(incoming.Value);
        }

        if (changed)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        // Pede mesmo quando o evento é velho: se o processo caiu entre gravar e pedir, a reentrega chega como velha.
        await queue.RequestAsync(command.CardId, cancellationToken);
        if (previousCardId is { } oldCard && oldCard != command.CardId)
        {
            await queue.RequestAsync(oldCard, cancellationToken);
        }

        return Result.Success();
    }
}
