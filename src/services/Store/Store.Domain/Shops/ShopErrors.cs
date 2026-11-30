using BuildingBlocks.SharedKernel;

namespace Store.Domain.Shops;

public static class ShopErrors
{
    public static readonly Error NameRequired = Error.Validation("Shop.NameRequired", "Informe o nome da loja.");

    public static readonly Error CityRequired = Error.Validation("Shop.CityRequired", "Informe a cidade da loja.");

    public static readonly Error InvalidState =
        Error.Validation("Shop.InvalidState", "Informe a sigla de uma unidade da federação, como SP ou RJ.");

    public static readonly Error InvalidSlug = Error.Validation(
        "Shop.InvalidSlug",
        $"O endereço da loja (slug) precisa ter de {Slug.MinLength} a {Slug.MaxLength} caracteres: letras minúsculas sem acento, " +
        "números e hífens entre as palavras (ex.: toca-do-dragao). Se o nome não gerar um endereço válido, informe o slug.");

    public static readonly Error SlugAlreadyTaken =
        Error.Conflict("Shop.SlugAlreadyTaken", "Já existe uma loja com este endereço (slug). Escolha outro.");

    public static readonly Error NotFound = Error.NotFound("Shop.NotFound", "Loja não encontrada.");

    public static Error TooLong(string field, int max) =>
        Error.Validation($"Shop.{field}TooLong", $"{field} aceita no máximo {max} caracteres.");
}
