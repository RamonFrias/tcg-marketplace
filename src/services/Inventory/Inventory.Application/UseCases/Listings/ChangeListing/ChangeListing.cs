using BuildingBlocks.Application;
using BuildingBlocks.SharedKernel;
using FluentValidation;
using Inventory.Application.Abstractions;
using Inventory.Application.IntegrationEvents;
using Inventory.Domain.Listings;

namespace Inventory.Application.UseCases.Listings.ChangeListing;

/// <summary>Troca o preço da oferta (em reais).</summary>
public sealed record ChangeListingPriceCommand(Guid ListingId, decimal Price) : ICommand;

/// <summary>Define o estoque disponível da oferta. Zero deixa a oferta esgotada.</summary>
public sealed record ChangeListingStockCommand(Guid ListingId, int Quantity) : ICommand;

public sealed class ChangeListingPriceValidator : AbstractValidator<ChangeListingPriceCommand>
{
    public ChangeListingPriceValidator()
    {
        RuleFor(c => c.Price)
            .GreaterThan(0m).WithMessage(ListingErrors.PriceMustBePositive.Message)
            .LessThanOrEqualTo(Money.MaxAmount).WithMessage(MoneyErrors.TooLarge.Message);
    }
}

public sealed class ChangeListingStockValidator : AbstractValidator<ChangeListingStockCommand>
{
    public ChangeListingStockValidator()
    {
        RuleFor(c => c.Quantity)
            .InclusiveBetween(0, Listing.MaxQuantity)
            .WithMessage(ListingErrors.InvalidQuantity.Message);
    }
}

public sealed class ChangeListingPriceHandler(
    IListingRepository listings,
    IIntegrationEventPublisher publisher,
    IUnitOfWork unitOfWork,
    TimeProvider clock)
    : ICommandHandler<ChangeListingPriceCommand>
{
    public async Task<Result> Handle(ChangeListingPriceCommand command, CancellationToken cancellationToken)
    {
        var price = Money.Create(command.Price, Money.Brazil);
        if (price.IsFailure)
        {
            return Result.Failure(price.Error);
        }

        return await ListingChange.ApplyAsync(
            new(listings, publisher, unitOfWork, clock),
            command.ListingId,
            (listing, now) => listing.ChangePrice(price.Value, now),
            cancellationToken);
    }
}

public sealed class ChangeListingStockHandler(
    IListingRepository listings,
    IIntegrationEventPublisher publisher,
    IUnitOfWork unitOfWork,
    TimeProvider clock)
    : ICommandHandler<ChangeListingStockCommand>
{
    public Task<Result> Handle(ChangeListingStockCommand command, CancellationToken cancellationToken) =>
        ListingChange.ApplyAsync(
            new(listings, publisher, unitOfWork, clock),
            command.ListingId,
            (listing, now) => listing.ChangeQuantity(command.Quantity, now),
            cancellationToken);
}

/// <summary>
/// Passos comuns de uma alteração: carregar, aplicar a regra do domínio, publicar o estado novo e salvar com
/// concorrência otimista. Se a regra não mudou nada (mesmo valor), não salva nem publica.
/// </summary>
internal static class ListingChange
{
    public static async Task<Result> ApplyAsync(
        ListingChangeServices services,
        Guid listingId,
        Func<Listing, DateTimeOffset, Result> change,
        CancellationToken cancellationToken)
    {
        var listing = await services.Listings.GetByIdAsync(new ListingId(listingId), cancellationToken);
        if (listing is null)
        {
            return Result.Failure(ListingErrors.NotFound);
        }

        var revision = listing.Revision;
        var now = services.Clock.GetUtcNow();
        var changed = change(listing, now);
        if (changed.IsFailure || listing.Revision == revision)
        {
            return changed;
        }

        services.Publisher.Publish(ListingIntegrationEvents.Updated(listing, now));
        try
        {
            await services.UnitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConcurrencyConflictException)
        {
            // Outra alteração gravou a oferta depois da leitura (a revisão mudou): quem chamou lê de novo e repete.
            // O evento publicado acima estava no mesmo SaveChanges e não foi gravado.
            return Result.Failure(ListingErrors.ConcurrencyConflict);
        }

        return Result.Success();
    }
}

internal sealed record ListingChangeServices(
    IListingRepository Listings,
    IIntegrationEventPublisher Publisher,
    IUnitOfWork UnitOfWork,
    TimeProvider Clock);
