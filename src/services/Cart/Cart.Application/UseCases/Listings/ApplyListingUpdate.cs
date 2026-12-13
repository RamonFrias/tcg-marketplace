using BuildingBlocks.Application;
using BuildingBlocks.SharedKernel;
using Cart.Application.Abstractions;
using Cart.Domain.Listings;

namespace Cart.Application.UseCases.Listings;

/// <summary>Uma oferta foi criada ou alterada no Inventory (evento ListingUpdated, com o estado inteiro).</summary>
public sealed record ApplyListingUpdateCommand(
    Guid ListingId,
    Guid ShopId,
    Guid CardId,
    string Condition,
    string Language,
    bool IsFoil,
    string? Edition,
    decimal Price,
    string Currency,
    int Quantity,
    int Revision) : ICommand;

/// <summary>
/// Guarda o estado da oferta se a revisão for mais nova. A revisão faz o papel do Inbox: evento repetido ou fora de
/// ordem não volta o estado. Duas entregas simultâneas da primeira revisão colidem na chave e a segunda volta para a
/// fila; na reentrega, a revisão já gravada a descarta.
/// </summary>
public sealed class ApplyListingUpdateHandler(
    ICartListingRepository listings,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<ApplyListingUpdateCommand>
{
    public async Task<Result> Handle(ApplyListingUpdateCommand command, CancellationToken cancellationToken)
    {
        var incoming = CartListing.Create(
            command.ListingId,
            command.ShopId,
            command.CardId,
            command.Condition,
            command.Language,
            command.IsFoil,
            command.Edition,
            command.Price,
            command.Currency,
            command.Quantity,
            command.Revision,
            clock.GetUtcNow());
        if (incoming.IsFailure)
        {
            // O Inventory só aceita preço positivo em reais (Listing.ValidatePrice): um evento assim é bug de contrato e vai
            // para a dead-letter, onde aparece no dashboard. A cópia fica na última revisão válida.
            return Result.Failure(incoming.Error);
        }

        var existing = await listings.FindAsync(command.ListingId, cancellationToken);
        if (existing is null)
        {
            listings.Add(incoming.Value);
        }
        else if (!existing.ApplyIfNewer(incoming.Value))
        {
            return Result.Success();
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
