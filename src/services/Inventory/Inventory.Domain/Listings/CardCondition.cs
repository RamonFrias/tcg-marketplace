namespace Inventory.Domain.Listings;

/// <summary>Estado de conservação do card, da melhor para a pior. Na API vai pela sigla usada no mercado (NM, LP...).</summary>
public enum CardCondition
{
    NearMint = 1,
    LightlyPlayed = 2,
    ModeratelyPlayed = 3,
    HeavilyPlayed = 4,
    Damaged = 5,
}

public static class CardConditions
{
    /// <summary>Siglas aceitas, da melhor para a pior condição.</summary>
    public static IReadOnlyList<string> Codes { get; } = ["NM", "LP", "MP", "HP", "DMG"];

    public static bool TryParse(string? code, out CardCondition condition)
    {
        condition = default;
        switch (code?.Trim().ToUpperInvariant())
        {
            case "NM":
                condition = CardCondition.NearMint;
                return true;
            case "LP":
                condition = CardCondition.LightlyPlayed;
                return true;
            case "MP":
                condition = CardCondition.ModeratelyPlayed;
                return true;
            case "HP":
                condition = CardCondition.HeavilyPlayed;
                return true;
            case "DMG":
                condition = CardCondition.Damaged;
                return true;
            default:
                return false;
        }
    }

    public static string Code(this CardCondition condition) => condition switch
    {
        CardCondition.NearMint => "NM",
        CardCondition.LightlyPlayed => "LP",
        CardCondition.ModeratelyPlayed => "MP",
        CardCondition.HeavilyPlayed => "HP",
        CardCondition.Damaged => "DMG",
        _ => throw new ArgumentOutOfRangeException(nameof(condition), condition, "Condição desconhecida."),
    };
}
