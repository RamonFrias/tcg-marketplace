namespace Store.Domain.Shops;

/// <summary>Siglas das 27 unidades da federação. A loja guarda a sigla em maiúsculas (SP, RJ...).</summary>
public static class BrazilianStates
{
    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "AC", "AL", "AP", "AM", "BA", "CE", "DF", "ES", "GO", "MA", "MT", "MS", "MG", "PA",
        "PB", "PR", "PE", "PI", "RJ", "RN", "RS", "RO", "RR", "SC", "SP", "SE", "TO",
    };

    public static bool TryNormalize(string? value, out string state)
    {
        state = (value ?? string.Empty).Trim().ToUpperInvariant();
        if (All.Contains(state))
        {
            return true;
        }

        state = string.Empty;
        return false;
    }
}
