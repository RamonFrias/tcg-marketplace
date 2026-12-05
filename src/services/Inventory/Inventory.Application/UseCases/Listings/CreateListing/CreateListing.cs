using System.Text.Json.Serialization;
using BuildingBlocks.Application;
using BuildingBlocks.SharedKernel;
using Inventory.Application.IntegrationEvents;
using FluentValidation;
using Inventory.Application.Abstractions;
using Inventory.Domain.Listings;

namespace Inventory.Application.UseCases.Listings.CreateListing;

/// <summary>
/// Cadastra uma oferta de uma loja para um card. Preço em reais; condição e idioma pelas siglas. Só o dono da loja (ou
/// um admin) cadastra: Actor vem do token, preenchido pela borda.
/// </summary>
public sealed record CreateListingCommand(
    Guid ShopId,
    Guid CardId,
    string Condition,
    string Language,
    bool Foil,
    string? Edition,
    decimal Price,
    int Quantity,
    [property: JsonIgnore] Actor? Actor = null) : ICommand<Guid>;

public sealed class CreateListingValidator : AbstractValidator<CreateListingCommand>
{
    public CreateListingValidator()
    {
        RuleFor(c => c.ShopId).NotEmpty().WithMessage(ListingErrors.ShopRequired.Message);
        RuleFor(c => c.CardId).NotEmpty().WithMessage(ListingErrors.CardRequired.Message);
        RuleFor(c => c.Condition)
            .Must(condition => CardConditions.TryParse(condition, out _))
            .WithMessage(ListingErrors.InvalidCondition.Message);
        RuleFor(c => c.Language)
            .Must(language => CardLanguages.TryNormalize(language, out _))
            .WithMessage(ListingErrors.InvalidLanguage.Message);
        RuleFor(c => c.Edition)
            .Must(edition => edition is null || edition.Trim().Length <= Listing.MaxEditionLength)
            .WithMessage(ListingErrors.EditionTooLong.Message);
        RuleFor(c => c.Price)
            .GreaterThan(0m).WithMessage(ListingErrors.PriceMustBePositive.Message)
            .LessThanOrEqualTo(Money.MaxAmount).WithMessage(MoneyErrors.TooLarge.Message);
        RuleFor(c => c.Quantity)
            .InclusiveBetween(1, Listing.MaxQuantity)
            .WithMessage(ListingErrors.InvalidInitialQuantity.Message);
    }
}

public sealed class CreateListingHandler(
    IListingRepository listings,
    IReferenceRepository references,
    IIntegrationEventPublisher publisher,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<CreateListingCommand, Guid>
{
    public async Task<Result<Guid>> Handle(CreateListingCommand command, CancellationToken cancellationToken)
    {
        if (!CardConditions.TryParse(command.Condition, out var condition))
        {
            return ListingErrors.InvalidCondition;
        }

        var price = Money.Create(command.Price, Money.Brazil);
        if (price.IsFailure)
        {
            return price.Error;
        }

        var now = clock.GetUtcNow();
        var created = Listing.Create(
            command.ShopId,
            command.CardId,
            condition,
            command.Language,
            command.Foil,
            command.Edition,
            price.Value,
            command.Quantity,
            now);
        if (created.IsFailure)
        {
            return created.Error;
        }

        // Loja e card são de outros serviços: o Inventory confere nas referências que recebeu por evento.
        var shop = await references.FindShopAsync(command.ShopId, cancellationToken);
        if (shop is null)
        {
            return ListingErrors.UnknownShop;
        }

        if (command.Actor?.CanManage(shop.OwnerId) != true)
        {
            return ListingErrors.NotShopOwner;
        }

        if (!await references.CardExistsAsync(command.CardId, cancellationToken))
        {
            return ListingErrors.UnknownCard;
        }

        var listing = created.Value;
        if (await listings.VariantExistsAsync(listing, cancellationToken))
        {
            return ListingErrors.AlreadyExists;
        }

        listings.Add(listing);
        publisher.Publish(ListingIntegrationEvents.Updated(listing, now));
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DuplicateKeyException)
        {
            // Outra oferta igual chegou entre a checagem e o insert (índice único no banco).
            return ListingErrors.AlreadyExists;
        }

        return listing.Id.Value;
    }
}
