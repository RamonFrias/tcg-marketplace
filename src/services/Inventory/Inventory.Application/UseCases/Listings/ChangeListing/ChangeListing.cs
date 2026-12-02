using BuildingBlocks.Application;
using BuildingBlocks.SharedKernel;
using FluentValidation;
using Inventory.Application.Abstractions;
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

public sealed class ChangeListingPriceHandler(IListingRepository listings, IUnitOfWork unitOfWork, TimeProvider clock)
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
            listings,
            unitOfWork,
            command.ListingId,
            listing => listing.ChangePrice(price.Value, clock.GetUtcNow()),
            cancellationToken);
    }
}

public sealed class ChangeListingStockHandler(IListingRepository listings, IUnitOfWork unitOfWork, TimeProvider clock)
    : ICommandHandler<ChangeListingStockCommand>
{
    public Task<Result> Handle(ChangeListingStockCommand command, CancellationToken cancellationToken) =>
        ListingChange.ApplyAsync(
            listings,
            unitOfWork,
            command.ListingId,
            listing => listing.ChangeQuantity(command.Quantity, clock.GetUtcNow()),
            cancellationToken);
}

/// <summary>Passos comuns de uma alteração: carregar, aplicar a regra do domínio e salvar com concorrência otimista.</summary>
internal static class ListingChange
{
    public static async Task<Result> ApplyAsync(
        IListingRepository listings,
        IUnitOfWork unitOfWork,
        Guid listingId,
        Func<Listing, Result> change,
        CancellationToken cancellationToken)
    {
        var listing = await listings.GetByIdAsync(new ListingId(listingId), cancellationToken);
        if (listing is null)
        {
            return Result.Failure(ListingErrors.NotFound);
        }

        var changed = change(listing);
        if (changed.IsFailure)
        {
            return changed;
        }

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConcurrencyConflictException)
        {
            // Outra alteração gravou a oferta depois da leitura (xmin mudou): quem chamou lê de novo e repete.
            return Result.Failure(ListingErrors.ConcurrencyConflict);
        }

        return Result.Success();
    }
}
