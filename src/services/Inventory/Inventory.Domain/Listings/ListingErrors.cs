using BuildingBlocks.SharedKernel;

namespace Inventory.Domain.Listings;

public static class ListingErrors
{
    public static readonly Error NotShopOwner =
        Error.Forbidden("Listing.NotShopOwner", "Só o dono da loja (ou um admin) pode cadastrar e alterar as ofertas dela.");

    public static readonly Error ShopRequired = Error.Validation("Listing.ShopRequired", "Informe a loja da oferta.");

    public static readonly Error CardRequired = Error.Validation("Listing.CardRequired", "Informe o card da oferta.");

    public static readonly Error InvalidCondition = Error.Validation(
        "Listing.InvalidCondition",
        $"Informe a condição do card: {string.Join(", ", CardConditions.Codes)}.");

    public static readonly Error InvalidLanguage = Error.Validation(
        "Listing.InvalidLanguage",
        $"Informe o idioma do card pela sigla: {string.Join(", ", CardLanguages.Codes)}.");

    public static readonly Error EditionTooLong = Error.Validation(
        "Listing.EditionTooLong",
        $"A edição aceita no máximo {Listing.MaxEditionLength} caracteres.");

    public static readonly Error UnsupportedCurrency =
        Error.Validation("Listing.UnsupportedCurrency", "O marketplace só aceita preço em reais (BRL).");

    public static readonly Error PriceMustBePositive =
        Error.Validation("Listing.PriceMustBePositive", "O preço precisa ser maior que zero.");

    public static readonly Error InvalidInitialQuantity = Error.Validation(
        "Listing.InvalidInitialQuantity",
        $"A oferta nasce com estoque de 1 a {Listing.MaxQuantity} unidades.");

    public static readonly Error InvalidQuantity = Error.Validation(
        "Listing.InvalidQuantity",
        $"O estoque vai de 0 (esgotado) a {Listing.MaxQuantity} unidades.");

    public static readonly Error UnknownShop = Error.Validation(
        "Listing.UnknownShop",
        "A loja informada não existe ou ainda não chegou ao Inventory. Se acabou de ser cadastrada, tente em alguns segundos.");

    public static readonly Error UnknownCard = Error.Validation(
        "Listing.UnknownCard",
        "O card informado não existe ou ainda não chegou ao Inventory. Se acabou de ser cadastrado, tente em alguns segundos.");

    public static readonly Error AlreadyExists = Error.Conflict(
        "Listing.AlreadyExists",
        "A loja já tem uma oferta deste card com a mesma condição, idioma, foil e edição. Altere o estoque dela.");

    public static readonly Error ConcurrencyConflict = Error.Conflict(
        "Listing.ConcurrencyConflict",
        "A oferta foi alterada por outra operação ao mesmo tempo. Consulte de novo e repita a alteração.");

    public static readonly Error NotFound = Error.NotFound("Listing.NotFound", "Oferta não encontrada.");

    public static readonly Error InsufficientStock =
        Error.Conflict("Listing.InsufficientStock", "A oferta não tem a quantidade pedida disponível.");
}
