using FluentValidation;
using Store.Domain.Shops;

namespace Store.Application.UseCases.Shops.RegisterShop;

/// <summary>
/// Valida o formato da entrada e aponta todos os campos com problema de uma vez (400 na borda HTTP).
/// Os tamanhos contam o texto sem espaços nas pontas, como o domínio faz.
/// </summary>
public sealed class RegisterShopValidator : AbstractValidator<RegisterShopCommand>
{
    public RegisterShopValidator()
    {
        RuleFor(c => c.Name)
            .NotEmpty().WithMessage("Informe o nome da loja.")
            .Must(name => FitsIn(name, Shop.MaxNameLength))
            .WithMessage($"O nome aceita no máximo {Shop.MaxNameLength} caracteres.");

        RuleFor(c => c.Slug)
            .Must(slug => Slug.Create(slug).IsSuccess)
            .When(c => !string.IsNullOrWhiteSpace(c.Slug))
            .WithMessage(ShopErrors.InvalidSlug.Message);

        RuleFor(c => c.City)
            .NotEmpty().WithMessage("Informe a cidade da loja.")
            .Must(city => FitsIn(city, Shop.MaxCityLength))
            .WithMessage($"A cidade aceita no máximo {Shop.MaxCityLength} caracteres.");

        RuleFor(c => c.State)
            .Must(state => BrazilianStates.TryNormalize(state, out _))
            .WithMessage(ShopErrors.InvalidState.Message);

        RuleFor(c => c.Description)
            .Must(description => FitsIn(description, Shop.MaxDescriptionLength))
            .WithMessage($"A descrição aceita no máximo {Shop.MaxDescriptionLength} caracteres.");
    }

    private static bool FitsIn(string? value, int max) => value is null || value.Trim().Length <= max;
}
