using System.Globalization;
using System.Text;
using BuildingBlocks.SharedKernel;

namespace Store.Domain.Shops;

/// <summary>
/// Endereço amigável e único da loja na URL (ex.: /lojas/toca-do-dragao): letras minúsculas sem acento,
/// números e hífen só entre as palavras.
/// </summary>
public sealed record Slug
{
    public const int MinLength = 3;
    public const int MaxLength = 60;

    private Slug(string value) => Value = value;

    public string Value { get; }

    public static Result<Slug> Create(string? value)
    {
        var normalized = (value ?? string.Empty).Trim().ToLowerInvariant();
        return IsValid(normalized) ? new Slug(normalized) : ShopErrors.InvalidSlug;
    }

    /// <summary>Gera o slug a partir do nome: tira acentos, troca o que não é letra ou número por hífen e corta no limite.</summary>
    public static Result<Slug> FromName(string? name)
    {
        var builder = new StringBuilder();
        var pendingHyphen = false;

        foreach (var c in (name ?? string.Empty).Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue; // acento separado da letra pelo FormD
            }

            var lower = char.ToLowerInvariant(c);
            if (char.IsAsciiLetterLower(lower) || char.IsAsciiDigit(lower))
            {
                if (pendingHyphen && builder.Length > 0)
                {
                    builder.Append('-');
                }

                builder.Append(lower);
                pendingHyphen = false;
            }
            else
            {
                pendingHyphen = true;
            }
        }

        var slug = builder.Length > MaxLength ? builder.ToString(0, MaxLength).TrimEnd('-') : builder.ToString();
        return Create(slug);
    }

    public override string ToString() => Value;

    private static bool IsValid(string value)
    {
        if (value.Length is < MinLength or > MaxLength || value[0] == '-' || value[^1] == '-')
        {
            return false;
        }

        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            var allowed = char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || (c == '-' && value[i - 1] != '-');
            if (!allowed)
            {
                return false;
            }
        }

        return true;
    }
}
