using BuildingBlocks.Contracts;
using BuildingBlocks.Contracts.Store;
using BuildingBlocks.Messaging.Outbox;

namespace BuildingBlocks.Tests.Messaging;

public class OutboxMessageTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    internal static ShopRegistered NewEvent() =>
        new(Guid.CreateVersion7(), Now, Guid.CreateVersion7(), "toca-do-dragao", "Toca do Dragão", "Campinas", "SP");

    [Fact]
    public void From_Evento_GuardaIdTipoTopicoEPayload()
    {
        var integrationEvent = NewEvent();

        var message = OutboxMessage.From(integrationEvent);

        Assert.Equal(integrationEvent.EventId, message.Id);
        Assert.Equal("ShopRegistered", message.Type);
        Assert.Equal("shop-registered", message.Topic);
        Assert.Equal(Now, message.OccurredAt);
        Assert.Equal(integrationEvent, IntegrationEventJson.Deserialize<ShopRegistered>(message.Payload));
        Assert.Null(message.ProcessedAt);
        Assert.Equal(0, message.Attempts);
        Assert.Null(message.NextAttemptAt);
        Assert.False(message.HasGivenUp);
    }

    [Fact]
    public void MarkFailed_IncrementaTentativasEGuardaOErro()
    {
        var message = OutboxMessage.From(NewEvent());

        message.MarkFailed("timeout", Now);
        message.MarkFailed("timeout de novo", Now);

        Assert.Equal(2, message.Attempts);
        Assert.Equal("timeout de novo", message.LastError);
        Assert.Null(message.ProcessedAt);
    }

    [Fact]
    public void MarkFailed_PrimeiraFalha_AgendaProximaTentativaEmDoisSegundos()
    {
        var message = OutboxMessage.From(NewEvent());

        message.MarkFailed("timeout", Now);

        Assert.Equal(Now.AddSeconds(2), message.NextAttemptAt);
    }

    [Fact]
    public void MarkFailed_ErroLongo_CortaNoLimiteDaColuna()
    {
        var message = OutboxMessage.From(NewEvent());

        message.MarkFailed(new string('x', OutboxMessage.MaxErrorLength + 10), Now);

        Assert.Equal(OutboxMessage.MaxErrorLength, message.LastError!.Length);
    }

    [Fact]
    public void MarkFailed_AteOLimiteDeTentativas_Desiste()
    {
        var message = OutboxMessage.From(NewEvent());

        for (var attempt = 1; attempt < OutboxMessage.MaxAttempts; attempt++)
        {
            message.MarkFailed("Service Bus fora", Now);
        }

        Assert.False(message.HasGivenUp);

        message.MarkFailed("Service Bus fora", Now);

        Assert.True(message.HasGivenUp);
    }

    [Fact]
    public void MarkPublished_DepoisDeFalhar_MarcaProcessadaELimpaOErro()
    {
        var message = OutboxMessage.From(NewEvent());
        message.MarkFailed("timeout", Now);

        message.MarkPublished(Now.AddSeconds(5));

        Assert.Equal(Now.AddSeconds(5), message.ProcessedAt);
        Assert.Null(message.LastError);
        Assert.Null(message.NextAttemptAt);
        Assert.Equal(1, message.Attempts);
        Assert.False(message.HasGivenUp);
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 4)]
    [InlineData(3, 8)]
    [InlineData(8, 256)]
    [InlineData(9, 300)]
    [InlineData(50, 300)]
    [InlineData(int.MaxValue, 300)]
    public void Backoff_DobraACadaTentativaAteCincoMinutos(int attempts, int expectedSeconds)
    {
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), OutboxMessage.Backoff(attempts));
    }

    [Fact]
    public void Backoff_TentativaZero_LancaExcecao()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => OutboxMessage.Backoff(0));
    }

    [Fact]
    public void MaxAttempts_ComEsperaCrescente_CobreMaisDeTresHorasDeBrokerFora()
    {
        var total = TimeSpan.Zero;
        for (var attempt = 1; attempt < OutboxMessage.MaxAttempts; attempt++)
        {
            total += OutboxMessage.Backoff(attempt);
        }

        Assert.True(total > TimeSpan.FromHours(3), $"Cobre só {total}.");
    }
}
