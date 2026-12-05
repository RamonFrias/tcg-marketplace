using Inventory.Domain.Listings;

namespace Inventory.Tests.Domain;

public class CardConditionsTests
{
    [Theory]
    [InlineData("NM", CardCondition.NearMint)]
    [InlineData("lp", CardCondition.LightlyPlayed)]
    [InlineData(" MP ", CardCondition.ModeratelyPlayed)]
    [InlineData("hp", CardCondition.HeavilyPlayed)]
    [InlineData("DMG", CardCondition.Damaged)]
    public void TryParse_CodigoConhecido_DevolveACondicao(string code, CardCondition expected)
    {
        Assert.True(CardConditions.TryParse(code, out var condition));
        Assert.Equal(expected, condition);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("EX")]
    [InlineData("NearMint")]
    [InlineData("1")]
    public void TryParse_CodigoDesconhecido_DevolveFalse(string? code)
    {
        Assert.False(CardConditions.TryParse(code, out _));
    }

    [Fact]
    public void Code_TodaCondicao_TemCodigoQueVoltaParaElaMesma()
    {
        foreach (var condition in Enum.GetValues<CardCondition>())
        {
            Assert.True(CardConditions.TryParse(condition.Code(), out var parsed));
            Assert.Equal(condition, parsed);
        }

        Assert.Equal(["NM", "LP", "MP", "HP", "DMG"], CardConditions.Codes);
    }
}
