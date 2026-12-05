using Inventory.Domain.Listings;

namespace Inventory.Tests.Domain;

public class CardLanguagesTests
{
    [Theory]
    [InlineData("PT", "PT")]
    [InlineData("en", "EN")]
    [InlineData(" ja ", "JA")]
    public void TryNormalize_CodigoConhecido_DevolveEmMaiusculas(string code, string expected)
    {
        Assert.True(CardLanguages.TryNormalize(code, out var normalized));
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("XX")]
    [InlineData("pt-BR")]
    [InlineData("portuguese")]
    public void TryNormalize_CodigoDesconhecido_DevolveFalse(string? code)
    {
        Assert.False(CardLanguages.TryNormalize(code, out _));
    }

    [Fact]
    public void Codes_TodosComDuasLetrasMaiusculas()
    {
        Assert.Contains("PT", CardLanguages.Codes);
        Assert.All(CardLanguages.Codes, code => Assert.Matches("^[A-Z]{2}$", code));
    }
}
