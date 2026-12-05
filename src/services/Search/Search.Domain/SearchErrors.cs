using BuildingBlocks.SharedKernel;

namespace Search.Domain;

public static class SearchErrors
{
    public static readonly Error InvalidCard =
        Error.Validation("Search.InvalidCard", "O evento do card chegou sem id, jogo ou nome.");

    public static readonly Error InvalidOffer =
        Error.Validation(
            "Search.InvalidOffer",
            "O evento da oferta chegou incompleto (ids, condição, idioma), com preço não positivo, estoque negativo ou revisão menor que 1.");

    public static readonly Error UnsupportedCurrency =
        Error.Validation("Search.UnsupportedCurrency", "O Search só indexa ofertas em reais (BRL).");

    public static readonly Error InvalidSort =
        Error.Validation("Search.InvalidSort", "Ordenação desconhecida. Use relevance, price, -price ou name.");

    public static readonly Error InvalidPriceRange =
        Error.Validation("Search.InvalidPriceRange", "O preço mínimo não pode ser maior que o máximo.");
}
