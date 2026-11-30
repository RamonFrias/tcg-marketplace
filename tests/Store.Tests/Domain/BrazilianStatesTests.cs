using Store.Domain.Shops;

namespace Store.Tests.Domain;

public class BrazilianStatesTests
{
    [Theory]
    [InlineData("SP", "SP")]
    [InlineData("rj", "RJ")]
    [InlineData(" df ", "DF")]
    [InlineData("to", "TO")]
    public void TryNormalize_SiglaValida_DevolveEmMaiusculas(string value, string expected)
    {
        Assert.True(BrazilianStates.TryNormalize(value, out var state));
        Assert.Equal(expected, state);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("XX")]
    [InlineData("S")]
    [InlineData("SPX")]
    [InlineData("São Paulo")]
    public void TryNormalize_SiglaInvalida_RetornaFalso(string? value)
    {
        Assert.False(BrazilianStates.TryNormalize(value, out _));
    }

    [Fact]
    public void All_TemAs27UnidadesDaFederacao()
    {
        Assert.Equal(27, BrazilianStates.All.Count);
    }
}
