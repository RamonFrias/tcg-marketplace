namespace Inventory.Domain.Listings;

/// <summary>Idiomas de impressão aceitos numa oferta, pela sigla de duas letras (ISO 639-1) em maiúsculas.</summary>
public static class CardLanguages
{
    public static IReadOnlyList<string> Codes { get; } = ["PT", "EN", "ES", "FR", "DE", "IT", "JA", "KO", "ZH", "RU"];

    public static bool TryNormalize(string? code, out string normalized)
    {
        var candidate = code?.Trim().ToUpperInvariant() ?? string.Empty;
        normalized = Codes.Contains(candidate, StringComparer.Ordinal) ? candidate : string.Empty;
        return normalized.Length > 0;
    }
}
