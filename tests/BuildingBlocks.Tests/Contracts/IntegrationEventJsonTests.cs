using BuildingBlocks.Contracts;
using BuildingBlocks.Contracts.Store;

namespace BuildingBlocks.Tests.Contracts;

public class IntegrationEventJsonTests
{
    private static readonly ShopRegistered Event = new(
        Guid.CreateVersion7(),
        new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero),
        Guid.CreateVersion7(),
        "toca-do-dragao",
        "Toca do Dragão",
        "Campinas",
        "SP");

    [Fact]
    public void Serialize_Evento_UsaCamelCaseEVoltaIgualAoLer()
    {
        var json = IntegrationEventJson.Serialize(Event);

        Assert.Contains("\"shopId\":", json, StringComparison.Ordinal);
        Assert.Contains("\"eventId\":", json, StringComparison.Ordinal);
        Assert.Equal(Event, IntegrationEventJson.Deserialize<ShopRegistered>(json));
    }

    [Fact]
    public void Serialize_PeloTipoDeclaradoComoInterface_GravaOsCamposDoContrato()
    {
        IIntegrationEvent asInterface = Event;

        var json = IntegrationEventJson.Serialize(asInterface);

        Assert.Contains("\"slug\":\"toca-do-dragao\"", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{ isso não é json")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"eventId\":\"00000000-0000-0000-0000-000000000000\"}")]
    public void Deserialize_CorpoInvalidoOuSemEventId_DevolveNull(string json)
    {
        Assert.Null(IntegrationEventJson.Deserialize<ShopRegistered>(json));
    }
}
